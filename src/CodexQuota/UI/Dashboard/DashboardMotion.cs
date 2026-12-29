using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using CodexQuota.Analytics;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI.Dashboard;

internal readonly record struct GaugeFrame(float Percent, float Light = 0, float Pulse = 0,
    int Delay = 0, bool Changing = false, float? WavePhase = null)
{
    internal bool Moving => Changing || Light > 0 || Pulse > 0 || WavePhase.HasValue;

    internal static GaugeFrame At(int target, long nowMs, float? from = null,
        QuotaStyle style = QuotaStyle.AnimatedRing, long startedMs = 0)
    {
        if (style == QuotaStyle.OriginalRing) return new(target);
        var elapsedMs = nowMs - startedMs;
        if (style == QuotaStyle.WaterLevel)
        {
            // Keep the ripple clock independent of changes to the reading.
            const int transition = 540;
            const int wavePeriod = 2600;
            var wave = nowMs % wavePeriod / (float)wavePeriod;
            if (from is { } start && elapsedMs < transition)
            {
                var fraction = Smooth(elapsedMs / (float)transition);
                return new(start + (target - start) * fraction, Delay: 16, Changing: true, WavePhase: wave);
            }
            return target is > 0 and < 100 ? new(target, Delay: 33, WavePhase: wave) : new(target);
        }
        if (from is { } previous)
        {
            var duration = 480 + Math.Min(370, Math.Abs(target - previous) * 9);
            if (elapsedMs < duration + 290)
            {
                var t = Math.Min(1, elapsedMs / duration);
                var value = target + (previous - target) * (1 - t) * (1 - t) * (1 - t);
                var pulse = .76f * Smooth(t / .35f) * (1 - Smooth((elapsedMs - duration) / 290));
                return new(value, Pulse: pulse, Delay: t < 1 ? 16 : 33, Changing: true);
            }
            elapsedMs = 0;
        }
        if (target == 0) return default;
        const int period = 4400;
        var phase = (int)(elapsedMs % period);
        // Below 5% the cap occupies most of the arc. Keep the point in place.
        if (target < 5)
            return new(target, Pulse: .5f - .5f * MathF.Cos(MathF.Tau * phase / period), Delay: 50);
        var travel = period * (.32f + .0035f * target);
        if (phase < travel)
        {
            var t = phase / travel;
            return new(target, t * .56f + Smooth(t) * .44f, Delay: 33);
        }
        return new(target, Delay: period - phase);
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}

internal sealed partial class DashboardForm
{
    private const int ThemeDurationMs = 520;
    private readonly System.Diagnostics.Stopwatch _flight = new();
    private long _gaugeStart;
    private float? _gaugeFrom;
    private GaugeFrame _gaugeFrame;
    private CoverColors GaugeColors => CoverColors.For(_theme, _wallpaper == null, _scene);
    private float? _themeStart;
    private bool Flying => _flight.IsRunning && _flight.ElapsedMilliseconds < ValleyScene.FlightMs;

    private void StartFlight()
    {
        _flight.Reset();
        if (!State.Themed && Visible && _scene == CoverScene.Valley && _animate && _placement == CoverPlacement.Center &&
            ValleyScene.Hour(State.Now) is >= 5.5 and <= 18.75)
            _flight.Start();
    }

    private float ThemeProgress => Math.Min(1, _themeStart.GetValueOrDefault() +
        _blend.ElapsedMilliseconds / (float)ThemeDurationMs);

    private void ScheduleAnimation()
    {
        if (!Visible || IsDisposed || Disposing) return;
        var delay = _opening || _outgoing != null ? 15 :
            _animate && State.Busy ? 33 : Flying ? 50 : int.MaxValue;
        if (_animate && SeaOverview) delay = Math.Min(delay, PaperTideScene.FrameMs);
        if (Playing)
        {
            _landscapeTime.Start();
            delay = Math.Min(delay, PanelLandscape.FrameMs);
        }
        else _landscapeTime.Stop();
        if (!State.Themed && _animate && _outgoing == null && State.Page == DashPage.Overview && State.Snapshot is { } quota)
        {
            var frame = GaugeFrame.At(quota.RemainingPercent, Environment.TickCount64,
                _gaugeFrom, State.QuotaStyle, _gaugeStart);
            if (_gaugeFrame.Moving || frame.Moving)
            {
                var region = _water != null && frame.WavePhase.HasValue && !frame.Changing && !_gaugeFrame.Changing
                    ? _water.SurfaceBounds(LayoutMap.Hero.Y)
                    : QuotaGauge.Bounds(LayoutMap.Hero.Y);
                Invalidate(ToClient(region));
            }
            if (_gaugeFrom != null && !frame.Changing) SettleGauge();
            _gaugeFrame = frame;
            if (frame.Delay > 0) delay = Math.Min(delay, frame.Delay);
        }
        if (delay != int.MaxValue) _timer.Interval = delay;
        _timer.Enabled = delay != int.MaxValue;
    }

    private void UpdateGauge(DashboardState next, bool reset)
    {
        if (reset || State.Snapshot?.WindowDurationMinutes != next.Snapshot?.WindowDurationMinutes)
        {
            SettleGauge();
            return;
        }
        if (next.Themed || !Visible || !_animate || _outgoing != null || next.Page != DashPage.Overview ||
            next.QuotaStyle == QuotaStyle.OriginalRing ||
            State.Snapshot is not { } before || next.Snapshot is not { } after ||
            before.RemainingPercent == after.RemainingPercent) return;
        _gaugeFrom = _gaugeFrom == null ? before.RemainingPercent : _gaugeFrame.Percent;
        _gaugeStart = Environment.TickCount64;
    }

    // A changing value leaves the cached scenery bare under the dial. Paint its final
    // value once, including before the layer is handed off to a page or theme wipe.
    private void SettleGauge()
    {
        if (_gaugeFrom != null && _layer != null && !LiveWater)
        {
            using var g = Graphics.FromImage(_layer);
            using var d = new DashCanvas(g, DashboardColors.For(_theme), _fit.Scale);
            QuotaGauge.Draw(d, LayoutMap.Hero.Y, GaugeColors, State.QuotaStyle, State.Snapshot?.RemainingPercent);
        }
        _gaugeFrom = null;
        _gaugeFrame = default;
        _gaugeStart = Environment.TickCount64;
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
        if (State.Busy) Invalidate(ToClient(LayoutMap.Footer));
        if ((Playing || _animate && SeaOverview) && _outgoing == null)
            Invalidate(ToClient(LayoutMap.Hero));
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
        SettleGauge();
        // Reverse a running wipe at its current position instead of restarting at the edge.
        var start = IsChangingTheme ? 1 - ThemeProgress : 0;
        EndTransition();
        if (!_animate || !Visible || _opening || _layer == null) return;
        CaptureOutgoing();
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
            DrawThemeWipe(g, _outgoing, _fit.Scale, _theme, night, State.Themed);
            return night;
        }
        var opacity = (float)Math.Clamp(1 - _blend.Elapsed.TotalMilliseconds / 125, 0, 1);
        using var settings = new ImageAttributes();
        settings.SetColorMatrix(new ColorMatrix { Matrix33 = opacity * opacity });
        var y = State.PanelTheme == PanelTheme.Ridge ? 0 : (int)Math.Round(94 * _fit.Scale);
        var height = (int)Math.Round(LayoutMap.Footer.Top * _fit.Scale) - y;
        var offset = State.Themed ? 0 : (int)Math.Round(7 * (1 - opacity) * _fit.Scale);
        g.DrawImage(_outgoing, new Rectangle(0, y, _outgoing.Width, height - offset),
            0, y + offset, _outgoing.Width, height - offset, GraphicsUnit.Pixel, settings);
        return null;
    }

    internal static void DrawThemeWipe(Graphics g, Bitmap previous, float scale, ResolvedTheme target, float night, bool compact = false)
    {
        // Reveal the already-rendered layers, leaving plots, text and cover untouched between frames.
        var bounds = compact ? DashboardLayout.CompactSwitch : DashboardLayout.ThemeBounds;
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
            var read = State.IsGemini ? _readGemini : _read;
            var report = await read(range, request.Token);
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
