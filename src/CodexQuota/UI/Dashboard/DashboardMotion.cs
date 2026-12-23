using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using CodexQuota.Analytics;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class DashboardForm
{
    private const int ThemeDurationMs = 520;
    private readonly System.Diagnostics.Stopwatch _flight = new();
    private float? _themeStart;
    private bool Flying => _flight.IsRunning && _flight.ElapsedMilliseconds < ValleyScene.FlightMs;

    private void StartFlight()
    {
        _flight.Reset();
        if (Visible && _valley && _animate && _placement == CoverPlacement.Center &&
            ValleyScene.Hour(State.Now) is >= 5.5 and <= 18.75)
            _flight.Start();
    }

    private float ThemeProgress => Math.Min(1, _themeStart.GetValueOrDefault() +
        _blend.ElapsedMilliseconds / (float)ThemeDurationMs);

    private void ScheduleAnimation()
    {
        if (!Visible || IsDisposed || Disposing) return;
        _timer.Interval = _opening || _outgoing != null ? 15 : State.Refreshing ? 33 : 50;
        _timer.Enabled = _opening || _outgoing != null || _animate && State.Refreshing || Flying;
    }

    private void TickAnimation()
    {
        if (_opening)
        {
            var frame = DetailsPopupAnimation.GetFrame(_motion.Elapsed);
            Opacity = frame.Opacity;
            Top = _fit.Bounds.Top + frame.OffsetY;
            _opening = !frame.IsComplete;
        }
        if (_outgoing != null)
        {
            if (IsChangingTheme ? ThemeProgress >= 1 : _blend.ElapsedMilliseconds >= 125)
                EndTransition();
            Invalidate();
        }
        if (State.Refreshing) Invalidate(ToClient(LayoutMap.Footer));
        if (_flight.IsRunning)
        {
            var band = LayoutMap.Hero;
            band.Height = 29;
            Invalidate(ToClient(band));
            if (!Flying) _flight.Reset();
        }
        ScheduleAnimation();
    }

    private void BeginThemeTransition()
    {
        // Reverse a running wipe at its current position instead of restarting at the edge.
        var start = IsChangingTheme ? 1 - ThemeProgress : 0;
        EndTransition();
        if (!_animate || !Visible || _opening || _layer == null) return;
        _outgoing = _layer;
        _layer = null;
        _themeStart = start;
        _blend.Restart();
    }

    private void EndTransition()
    {
        _outgoing?.Dispose();
        _outgoing = null;
        _themeStart = null;
        _blend.Reset();
    }

    private float? DrawTransition(Graphics g)
    {
        if (_outgoing == null) return null;
        if (IsChangingTheme)
        {
            var t = _theme == ResolvedTheme.Dark ? ThemeProgress : 1 - ThemeProgress;
            var night = t * t * (3 - 2 * t);
            DrawThemeWipe(g, _outgoing, _fit.Scale, _theme, night);
            return night;
        }
        var opacity = (float)Math.Clamp(1 - _blend.Elapsed.TotalMilliseconds / 125, 0, 1);
        using var settings = new ImageAttributes();
        settings.SetColorMatrix(new ColorMatrix { Matrix33 = opacity * opacity });
        var y = (int)Math.Round(94 * _fit.Scale);
        var height = (int)Math.Round(LayoutMap.Footer.Top * _fit.Scale) - y;
        var offset = (int)Math.Round(7 * (1 - opacity) * _fit.Scale);
        g.DrawImage(_outgoing, new Rectangle(0, y, _outgoing.Width, height - offset),
            0, y + offset, _outgoing.Width, height - offset, GraphicsUnit.Pixel, settings);
        return null;
    }

    internal static void DrawThemeWipe(Graphics g, Bitmap previous, float scale, ResolvedTheme target, float night)
    {
        // Reveal the already-rendered layers, leaving plots, text and cover untouched between frames.
        var bounds = DashboardLayout.ThemeBounds;
        var x = (bounds.Left + bounds.Width * .5f) * scale;
        var y = (bounds.Top + bounds.Height * .5f) * scale;
        var bottom = previous.Height - y;
        var radius = MathF.Sqrt(x * x + bottom * bottom) * night;
        if (radius < .5f || night >= 1)
        {
            if ((night >= 1) != (target == ResolvedTheme.Dark)) g.DrawImageUnscaled(previous, 0, 0);
            return;
        }
        using var circle = new GraphicsPath();
        circle.AddEllipse(x - radius, y - radius, radius * 2, radius * 2);
        var saved = g.Save();
        g.SetClip(circle, target == ResolvedTheme.Dark ? CombineMode.Exclude : CombineMode.Intersect);
        g.DrawImageUnscaled(previous, 0, 0);
        g.Restore(saved);
    }

    private void TickClock()
    {
        if (!Visible) return;
        var now = DateTimeOffset.Now;
        if (State.Now.ToUnixTimeSeconds() / 60 != now.ToUnixTimeSeconds() / 60)
        {
            Update(s => s with { Now = now });
            ClockTick?.Invoke();
        }
        if (State.Page == DashPage.Device && _reading == null &&
            (Environment.TickCount64 - _lastDeviceRefresh >= 60_000 || IsPreviousDay(now)))
            LoadDevice(State.LocalRange);
    }

    private bool IsPreviousDay(DateTimeOffset now) =>
        State.Device is { Range: LocalUsageRange.Today } report && report.AsOf < BeijingTime.StartOfDay(now);

    internal void RefreshDevice()
    {
        if (State.Page == DashPage.Device && Visible) LoadDevice(State.LocalRange);
    }

    private void CancelDevice()
    {
        _deviceGeneration++;
        _reading?.Cancel();
        _reading = null;
    }

    private async void LoadDevice(LocalUsageRange range)
    {
        CancelDevice();
        using var request = new CancellationTokenSource();
        _reading = request;
        var generation = _deviceGeneration;
        var keep = range == State.LocalRange && !IsPreviousDay(DateTimeOffset.UtcNow);
        Update(s => s with
        {
            LocalRange = range,
            DeviceState = LoadState.Loading,
            SelectedModel = keep ? s.SelectedModel : null,
            Device = keep ? s.Device : null,
            LocalPlot = keep ? s.LocalPlot : PlotSeries.Empty,
            ModelOffset = keep ? s.ModelOffset : 0
        });
        try
        {
            var report = await _read(range, request.Token);
            if (generation == _deviceGeneration && report.Range == range)
                Update(s => s.WithLocal(report));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or System.Security.SecurityException or OverflowException)
        {
            if (generation == _deviceGeneration)
                Update(s => s with { DeviceState = LoadState.Failed, SelectedModel = null, Device = null, LocalPlot = PlotSeries.Empty });
        }
        finally
        {
            if (generation == _deviceGeneration)
            {
                _reading = null;
                _lastDeviceRefresh = Environment.TickCount64;
            }
        }
    }
}
