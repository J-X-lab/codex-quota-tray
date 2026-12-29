using System.Diagnostics;
using CodexQuota.Analytics;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class DashboardForm : Form
{
    private readonly Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>> _read;
    private readonly Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>> _readGemini;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 30_000 };
    private readonly Stopwatch _motion = new();
    private readonly ToolTip _tips = new() { InitialDelay = 480, ReshowDelay = 100, ShowAlways = true };
    private Bitmap? _layer;
    private WaterDigits? _water;
    private bool LiveWater => !State.Themed && State.Page == DashPage.Overview && State.QuotaStyle == QuotaStyle.WaterLevel &&
        State.Snapshot?.RemainingPercent is > 0 and < 100;
    private Image? _wallpaper;
    private Bitmap? _defaultCover;
    private Bitmap? _alternateCover;
    private bool _loadingAlternateCover;
    private CoverScene _scene;
    private PaperTideScene? _tide;
    private long _tideStart;
    private bool SeaOverview => !State.Themed && _scene == CoverScene.PaperTide && State.Page == DashPage.Overview;
    private readonly Stopwatch _landscapeTime = new();
    private PanelLandscape? _landscape;
    private bool Playing => _animate && State.HasLandscape && !State.ScenePaused;
    private long _valleyMinute;
    private bool _valleyDual;
    private int _overlay;
    private CoverPlacement _placement = CoverPlacement.Center;
    private ResolvedTheme _theme;
    private Rectangle _work;
    private PopupFit _fit;
    private bool _nativeCorners;
    private bool _opening;
    private bool _moving;
    private DashAction? _hover;
    private CancellationTokenSource? _reading;
    private long _deviceGeneration;
    private long _lastDeviceRefresh;
    private Bitmap? _outgoing;
    private readonly Stopwatch _blend = new();
    private bool _animate;

    internal DashboardState State { get; private set; } = DashboardState.Initial;
    internal DashboardLayout LayoutMap { get; private set; }
    internal ChartProbe? Probe { get; private set; }
    internal DashAction? FocusAction { get; private set; }
    internal int RasterCount { get; private set; }
    internal bool IsChangingTheme => _themeStart.HasValue;
    internal event Action<DashAction>? Command;
    internal event Action? ClockTick;

    internal DashboardForm(Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>>? reader = null,
        Func<LocalUsageRange, CancellationToken, Task<LocalUsageReport>>? geminiReader = null)
    {
        _read = reader ?? new LocalUsageService().ReadAsync;
        _readGemini = geminiReader ?? LocalUsageService.ForAntigravity().ReadAsync;
        LayoutMap = DashboardLayout.Build(State);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "Codex 额度";
        AccessibleName = Text;
        KeyPreview = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.UserPaint, true);
        _timer.Tick += (_, _) => TickAnimation();
        _clock.Tick += (_, _) => TickClock();
        Deactivate += (_, _) => DismissIfUnpinned();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000;
            return cp;
        }
    }

    internal void Open(Rectangle work, bool animate = true)
    {
        _work = work;
        _animate = animate && SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;
        if (State.HasLandscape && State.MotionAllowed != _animate) Update(s => s with { MotionAllowed = _animate });
        var first = !Visible;
        if (first)
        {
            Location = new Point(work.Right - Width - 12, work.Bottom - Height - 12);
            _ = Handle;
        }
        Fit();
        if (first)
        {
            _gaugeStart = Environment.TickCount64;
            _tideStart = _gaugeStart;
            _opening = _animate;
            if (_opening)
            {
                _motion.Restart();
                Opacity = 0;
                Top = _fit.Bounds.Y + DetailsPopupAnimation.StartOffsetY;
            }
            Show();
            if (!Visible) return;
            _clock.Start();
            StartFlight();
            if (State.Page == DashPage.Device) LoadDevice(State.LocalRange);
        }
        else if (!_animate && _gaugeFrame.Moving)
        {
            SettleGauge();
            Invalidate(ToClient(QuotaGauge.Bounds(LayoutMap.Hero.Y)));
        }
        ScheduleAnimation();
        Activate();
    }

    internal void Update(Func<DashboardState, DashboardState> update)
    {
        if (IsDisposed || Disposing) return;
        var next = update(State);
        if (Visible && next.HasLandscape && next.MotionAllowed != _animate) next = next with { MotionAllowed = _animate };
        if (next.IsGemini && next.Page == DashPage.Account) next = next with { Page = DashPage.Overview };
        if (next == State) return;
        var changedProvider = next.Provider != State.Provider;
        if (changedProvider) Text = AccessibleName = $"{next.Provider} 额度";
        var newMinute = State.Now.ToUnixTimeSeconds() / 60 != next.Now.ToUnixTimeSeconds() / 60;
        var changedPage = State.Page != next.Page;
        var changedDesign = State.PanelTheme != next.PanelTheme;
        if (changedPage || changedProvider) CancelDevice();
        if (changedPage || changedProvider || changedDesign)
        {
            FocusAction = null;
            _hover = null;
            Cursor = Cursors.Default;
            _tips.SetToolTip(this, null);
        }
        // A local agy selection spans all accounts and remains usable while quota verification changes.
        var changedAccount = changedProvider || !next.IsGeminiDevice &&
            (State.Snapshot?.AccountStamp != next.Snapshot?.AccountStamp || State.Snapshot != null && next.Snapshot == null);
        if (next.SelectedDay != null && (changedPage || changedAccount || next.Device == null))
            next = next.SelectDay(null);
        var nextLayout = DashboardLayout.Build(next);
        var changedStyle = changedDesign || State.QuotaStyle != next.QuotaStyle;
        UpdateGauge(next, changedPage || changedAccount || changedStyle);
        if (changedPage || changedAccount || changedStyle || nextLayout.Height != LayoutMap.Height) EndTransition();
        Probe = changedPage || changedAccount || changedDesign && Probe?.Locked != true ? null : RemapProbe(next, nextLayout);
        if (FocusAction is { } key && !nextLayout.Has(key)) FocusAction = null;
        var blend = changedPage && !changedDesign && !changedAccount && Visible && _animate && !_opening && _layer != null &&
            nextLayout.Height == LayoutMap.Height;
        if (blend)
        {
            CaptureOutgoing();
            _blend.Restart();
        }
        State = next;
        LayoutMap = nextLayout;
        if (changedDesign)
        {
            _landscapeTime.Reset();
            ReleaseLandscape();
            ReleaseTide();
            if (State.Themed)
            {
                _wallpaper?.Dispose();
                _wallpaper = null;
            }
            ReleaseAlternateCover();
            _defaultCover?.Dispose();
            _defaultCover = null;
        }
        if ((changedPage || changedDesign) && SeaOverview) _tideStart = Environment.TickCount64;
        if (changedDesign || newMinute && !Flying) StartFlight();
        UpdateDescription();
        Dirty();
        if (Visible) Fit();
        ScheduleAnimation();
    }

    internal void ApplyTheme(ResolvedTheme theme)
    {
        if (_theme == theme) return;
        BeginThemeTransition();
        _theme = theme;
        ReleaseLandscape();
        if (_scene == CoverScene.Default) (_defaultCover, _alternateCover) = (_alternateCover, _defaultCover);
        if (!Visible) ReleaseAlternateCover();
        Dirty();
        ScheduleAnimation();
    }

    // Start decoding only when the user approaches the switch. Never wait for a worker on the UI thread.
    private async void WarmAlternateCover()
    {
        if (State.Themed || !Visible || _scene != CoverScene.Default || _wallpaper != null || _alternateCover != null || _loadingAlternateCover) return;
        var current = _theme;
        _loadingAlternateCover = true;
        try
        {
            var cover = await Task.Run(() => BackgroundSettingsService.LoadDefaultCover(current == ResolvedTheme.Dark));
            if (IsDisposed || Disposing || !Visible || State.Themed || _scene != CoverScene.Default || _wallpaper != null || _theme != current || _alternateCover != null)
                cover.Dispose();
            else
                _alternateCover = cover;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException
            or System.Runtime.InteropServices.ExternalException)
        {
            // A failed preload leaves the normal on-demand path intact.
        }
        finally { _loadingAlternateCover = false; }
    }

    private void ReleaseAlternateCover()
    {
        _alternateCover?.Dispose();
        _alternateCover = null;
    }

    internal void ApplyBackground(Image? wallpaper, int overlay, CoverPlacement placement, CoverScene scene = CoverScene.Default)
    {
        var next = wallpaper == null ? null : new Bitmap(wallpaper);
        EndTransition();
        _wallpaper?.Dispose();
        _wallpaper = next;
        _scene = next == null ? scene : CoverScene.Default;
        ReleaseTide();
        _tideStart = Environment.TickCount64;
        _defaultCover?.Dispose();
        _defaultCover = null;
        ReleaseAlternateCover();
        _overlay = overlay;
        _placement = placement;
        Dirty();
        StartFlight();
        ScheduleAnimation();
    }

    private Image CurrentCover()
    {
        if (_wallpaper != null) return _wallpaper;
        if (_scene == CoverScene.Default) return _defaultCover ??= BackgroundSettingsService.LoadDefaultCover(_theme == ResolvedTheme.Light);
        var minute = State.Now.ToUnixTimeSeconds() / 60;
        var dual = State.Page == DashPage.Overview && State.Snapshot?.SecondaryWindow != null;
        if (_scene == CoverScene.PaperTide)
        {
            if (_tide == null || _tide.Minute != minute || _tide.Dual != dual)
            {
                ReleaseTide();
                _tide = new PaperTideScene(State.Now, dual);
            }
            if (!SeaOverview || !_animate) _tide.Draw(0);
            return _tide.Frame;
        }
        if (_defaultCover == null || _valleyMinute != minute || _valleyDual != dual)
        {
            var frame = ValleyScene.Render(State.Now, dual);
            _defaultCover?.Dispose();
            _defaultCover = frame;
            _valleyMinute = minute;
            _valleyDual = dual;
        }
        return _defaultCover;
    }

    private void ReleaseTide()
    {
        _tide?.Dispose();
        _tide = null;
    }

    private void ReleaseLandscape()
    {
        _landscape?.Dispose();
        _landscape = null;
    }

    private void PaintLandscape(Graphics graphics)
    {
        var colors = DashboardColors.For(_theme, State.PanelTheme);
        _landscape ??= PanelLandscape.Create(colors, LayoutMap.Hero.Size, _fit.Scale);
        using var d = new DashCanvas(graphics, colors, _fit.Scale);
        _landscape.Draw(d, LayoutMap.Hero, State, (float)_landscapeTime.Elapsed.TotalSeconds);
    }

    private void PaintTide(Graphics graphics)
    {
        if (_tide == null) return;
        var r = LayoutMap.Hero;
        var s = _fit.Scale;
        var crop = CoverCrop.Source(_tide.Frame.Size, r.Size, _placement);
        var target = new RectangleF(r.X * s, r.Y * s, r.Width * s, r.Height * s);
        graphics.DrawImage(_tide.Frame, target, crop, GraphicsUnit.Pixel);
    }

    internal void DismissIfUnpinned()
    {
        if (!State.Pinned) Hide();
    }

    private void Fit()
    {
        if (_moving || _work.IsEmpty) return;
        _moving = true;
        try
        {
            var fit = PopupFit.For(_work, DeviceDpi, LayoutMap.Height);
            if (_fit.Scale != fit.Scale) { EndTransition(); ReleaseLandscape(); Dirty(); }
            _fit = fit;
            if (Size != fit.Bounds.Size || (!_opening && Location != fit.Bounds.Location))
            {
                Bounds = fit.Bounds;
                ShapeWindow();
            }
        }
        finally { _moving = false; }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_moving) return;
        _work = Screen.FromRectangle(e.SuggestedRectangle).WorkingArea;
        Fit();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _nativeCorners = DetailsCardChrome.TryEnableDwmRoundedCorners(Handle);
        ShapeWindow();
    }

    private void ShapeWindow()
    {
        if (!IsHandleCreated || ClientSize.IsEmpty) return;
        var previous = Region;
        Region = _nativeCorners ? null : DetailsCardChrome.CreateFallbackRegion(ClientRectangle, DeviceDpi);
        previous?.Dispose();
    }

    private void Dirty()
    {
        _water?.Dispose();
        _water = null;
        _layer?.Dispose();
        _layer = null;
        if (Visible) Invalidate();
    }

    private void PaintWater(Graphics graphics)
    {
        _water ??= new WaterDigits(State.Snapshot!.RemainingPercent, GaugeColors);
        using var d = new DashCanvas(graphics, DashboardColors.For(_theme), _fit.Scale);
        QuotaGauge.DrawWater(d, LayoutMap.Hero.Y, GaugeColors, _water, _gaugeFrame.WavePhase ?? 0);
    }

    private void CaptureOutgoing()
    {
        if (_layer != null && (SeaOverview || State.HasLandscape))
        {
            var frozen = new Bitmap(_layer.Width, _layer.Height, _layer.PixelFormat);
            using (var g = Graphics.FromImage(frozen))
            {
                if (State.HasLandscape) PaintLandscape(g);
                else PaintTide(g);
                g.DrawImageUnscaled(_layer, 0, 0);
            }
            _layer.Dispose();
            _layer = frozen;
        }
        // Freeze the moving surface into the old page before it fades or wipes away.
        if (_layer != null && LiveWater)
        {
            using var g = Graphics.FromImage(_layer);
            PaintWater(g);
        }
        _outgoing?.Dispose();
        _outgoing = _layer;
        _layer = null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_fit.Scale <= 0) return;
        if (_layer == null)
        {
            _layer = DashboardRenderer.Render(State, LayoutMap, _theme, _fit.Scale, State.Themed ? null : CurrentCover(), _overlay, _placement,
                usingDefault: _wallpaper == null, scene: _scene, deferGauge: _gaugeFrom != null || LiveWater,
                deferCover: SeaOverview || State.HasLandscape);
            RasterCount++;
        }
        if (State.HasLandscape && e.ClipRectangle.IntersectsWith(ToClient(LayoutMap.Hero)))
            PaintLandscape(e.Graphics);
        else if (SeaOverview && e.ClipRectangle.IntersectsWith(ToClient(LayoutMap.Hero)))
        {
            if (_animate && _outgoing == null)
                _tide?.Draw(Environment.TickCount64 - _tideStart);
            PaintTide(e.Graphics);
        }
        e.Graphics.DrawImageUnscaled(_layer, 0, 0);
        var gaugeBounds = ToClient(QuotaGauge.Bounds(LayoutMap.Hero.Y));
        if (LiveWater && _gaugeFrom == null && e.ClipRectangle.IntersectsWith(gaugeBounds))
            PaintWater(e.Graphics);
        var night = DrawTransition(e.Graphics);
        using var d = new DashCanvas(e.Graphics, DashboardColors.For(_theme, State.PanelTheme), _fit.Scale);
        if (_outgoing == null && _gaugeFrame.Moving && e.ClipRectangle.IntersectsWith(gaugeBounds))
        {
            if (_gaugeFrame.Changing)
                QuotaGauge.Draw(d, LayoutMap.Hero.Y, GaugeColors, State.QuotaStyle, _gaugeFrame.Percent,
                    _gaugeFrame.WavePhase ?? 0);
            if (State.QuotaStyle == QuotaStyle.AnimatedRing)
                QuotaRing.Highlight(d, LayoutMap.Hero.Y, GaugeColors, _gaugeFrame);
        }
        if (_outgoing == null && Flying)
            ValleyScene.DrawBirds(d.G, LayoutMap.Hero, _flight.Elapsed.TotalMilliseconds / ValleyScene.FlightMs);
        if (!State.Themed && State.Page == DashPage.Overview && gaugeBounds.Contains(e.ClipRectangle)) return;
        if (night.HasValue) DayNightSwitch.Draw(d, night.Value);
        DashboardRenderer.Overlay(d, LayoutMap, State, _hover, FocusAction, Probe,
            _animate && State.Busy ? Environment.TickCount64 % 960 * .375f : 0);
        if (!_nativeCorners)
            d.Round(new(.5f, .5f, DashboardLayout.Width - 1, LayoutMap.Height - 1), 16, Color.Transparent, d.C.Line);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            _clock.Stop();
            _timer.Stop();
            _opening = false;
            _motion.Reset();
            _flight.Reset();
            // Reopening the same design reuses its art, but never runs a timer while hidden.
            _landscapeTime.Stop();
            SettleGauge();
            EndTransition();
            ReleaseAlternateCover();
            if (_tide != null)
            {
                ReleaseTide();
                Dirty();
            }
            CancelDevice();
            SetProbe(null);
            FocusAction = null;
            _hover = null;
            _tips.Hide(this);
            Opacity = 1;
            if (State.Pinned) Update(s => s with { Pinned = false });
        }
        base.OnVisibleChanged(e);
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

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            CancelDevice();
            _water?.Dispose();
            _layer?.Dispose();
            _outgoing?.Dispose();
            _wallpaper?.Dispose();
            _defaultCover?.Dispose();
            ReleaseTide();
            ReleaseLandscape();
            ReleaseAlternateCover();
            _clock.Dispose();
            _timer.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }
}
