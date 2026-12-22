using System.Drawing.Imaging;
using CodexQuota.Analytics;
using CodexQuota.Domain;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class DashboardForm
{
    private void ScheduleAnimation()
    {
        if (!Visible || IsDisposed || Disposing) return;
        _timer.Interval = _opening || _outgoing != null ? 15 : 33;
        _timer.Enabled = _opening || _outgoing != null || _animate && State.Refreshing;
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
            if (_blend.ElapsedMilliseconds >= 125) EndTransition();
            Invalidate();
        }
        if (State.Refreshing) Invalidate(ToClient(LayoutMap.Footer));
        ScheduleAnimation();
    }

    private void EndTransition()
    {
        _outgoing?.Dispose();
        _outgoing = null;
        _blend.Reset();
    }

    private void DrawTransition(Graphics g)
    {
        if (_outgoing == null) return;
        var opacity = (float)Math.Clamp(1 - _blend.Elapsed.TotalMilliseconds / 125, 0, 1);
        using var settings = new ImageAttributes();
        settings.SetColorMatrix(new ColorMatrix { Matrix33 = opacity * opacity });
        var y = (int)Math.Round(94 * _fit.Scale);
        var height = (int)Math.Round(LayoutMap.Footer.Top * _fit.Scale) - y;
        var offset = (int)Math.Round(7 * (1 - opacity) * _fit.Scale);
        g.DrawImage(_outgoing, new Rectangle(0, y, _outgoing.Width, height - offset),
            0, y + offset, _outgoing.Width, height - offset, GraphicsUnit.Pixel, settings);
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
