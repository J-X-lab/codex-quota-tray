using CodexQuota.Analytics;

namespace CodexQuota.UI.Dashboard;

internal sealed partial class DashboardForm
{
    internal void Execute(DashAction action)
    {
        if (IsDisposed || Disposing) return;
        switch (action)
        {
            case DashAction.Close: Hide(); break;
            case DashAction.Pin: Update(s => s with { Pinned = !s.Pinned }); break;
            case DashAction.Account or DashAction.Device or DashAction.Overview:
                if (!LayoutMap.Has(action) || State.Page == (DashPage)action) return;
                Update(s => s with { Page = (DashPage)action });
                if (State.IsGemini || action == DashAction.Overview) ClockTick?.Invoke();
                if (action == DashAction.Device) LoadDevice(State.LocalRange);
                break;
            case DashAction.Refresh:
                if (State.Busy || !State.Refreshable) return;
                RefreshDevice();
                if (!State.IsGeminiDevice) Command?.Invoke(action);
                break;
            case >= DashAction.LocalHour and <= DashAction.LocalToday:
                LoadDevice((LocalUsageRange)(action - DashAction.LocalHour));
                break;
            case DashAction.LocalRetry: RefreshDevice(); break;
            case >= DashAction.ModelFirst and <= DashAction.ModelThird:
                if (!LayoutMap.Has(action)) return;
                var model = State.ModelRows[State.ModelOffset + (action - DashAction.ModelFirst)];
                Update(s => s.Filter(model == s.SelectedModel ? null : model));
                break;
            case DashAction.PreviousModels or DashAction.NextModels:
                if (!State.ShowModelPages) return;
                var pages = (State.ModelRows.Count + 2) / 3;
                var step = action == DashAction.NextModels ? 1 : -1;
                Update(s => s.Filter(null) with { ModelOffset = (s.ModelOffset / 3 + step + pages) % pages * 3 });
                break;
            default:
                if (LayoutMap.Has(action)) Command?.Invoke(action);
                break;
        }
    }

    private Point ToLogical(Point p) => new((int)(p.X / _fit.Scale), (int)(p.Y / _fit.Scale));
    private Rectangle ToClient(Rectangle r) => Rectangle.Ceiling(
        new(r.X * _fit.Scale - 2, r.Y * _fit.Scale - 2, r.Width * _fit.Scale + 4, r.Height * _fit.Scale + 4));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_fit.Scale <= 0) return;
        var pos = ToLogical(e.Location);
        var button = LayoutMap.Hit(pos);
        if (_hover != button?.Action)
        {
            var old = _hover;
            _hover = button?.Action;
            if (_hover == DashAction.Theme) WarmAlternateCover();
            _tips.SetToolTip(this, button?.Action is DashAction.QuotaToday or DashAction.LocalToday
                ? "今日（北京时间 00:00 至今）" : button?.Title);
            foreach (var t in LayoutMap.Targets)
                if (t.Action == old || t.Action == _hover) Invalidate(ToClient(t.Bounds));
        }
        Inspect(pos, false);
        Cursor = button != null ? Cursors.Hand : Probe != null ? Cursors.Cross : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_fit.Scale <= 0) return;
        if (e.Button != MouseButtons.Left) return;
        var pos = ToLogical(e.Location);
        FocusAction = null;
        if (LayoutMap.Hit(pos) is { } button)
        {
            if (Probe?.Locked != true) SetProbe(null);
            Execute(button.Action);
            Invalidate();
        }
        else Inspect(pos, true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        if (Probe?.Locked != true) SetProbe(null);
        Invalidate();
    }

    internal void Inspect(Point point, bool click)
    {
        if (Probe?.Locked == true && !click) return;
        foreach (var plot in LayoutMap.Plots)
        {
            var r = plot.Bounds;
            var series = State.Series(plot.Kind);
            var index = Rectangle.Inflate(r, 3, 5).Contains(point)
                ? series.Nearest((point.X - r.Left) / (float)r.Width)
                : PanelDial.BucketAt(LayoutMap.TokenDial, point, series.Points.Count);
            if (index < 0) continue;
            var same = Probe?.Kind == plot.Kind && Probe.Index == index;
            if (same && !click) return;
            SetProbe(same && click && Probe!.Locked ? null : new(plot.Kind, index, click));
            return;
        }
        SetProbe(null);
    }

    private void SetProbe(ChartProbe? next)
    {
        if (next is { Locked: true, Kind: PlotKind.Device, Anchor: null } && State.Device is { HasDailyBuckets: false } report)
        {
            var i = next.Index;
            var start = report.Buckets[i].Start;
            var end = i + 1 == report.Buckets.Count ? report.AsOf : report.Buckets[i + 1].Start;
            next = next with { Anchor = (start + (end - start) / 2).UtcTicks };
        }
        if (next?.Locked == true && FocusAction.HasValue)
        {
            FocusAction = null;
            Invalidate();
        }
        if (next == Probe) return;
        var old = Probe;
        Probe = next;
        if (next is { Locked: true, Kind: PlotKind.Device } && State.Device?.HasDailyBuckets == true)
            Update(s => s.SelectDay(next.Index));
        else if (State.SelectedDay != null)
            Update(s => s.SelectDay(null));
        foreach (var plot in LayoutMap.Plots)
            if (plot.Kind == old?.Kind || plot.Kind == next?.Kind)
                Invalidate(ToClient(plot.Card));
        if (!LayoutMap.TokenDial.IsEmpty) Invalidate(ToClient(LayoutMap.TokenDial));
        if (next?.Locked == true || old?.Locked == true)
        {
            UpdateDescription();
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.DescriptionChange, -1);
        }
    }

    private void UpdateDescription()
    {
        if (Probe is not { Locked: true } point)
        {
            AccessibleDescription = Describe(State);
            return;
        }
        var p = State.Series(point.Kind).Points[point.Index];
        AccessibleDescription = $"{point.Stamp(State)}  {p.Value:N0}" + (point.Kind == PlotKind.Quota ? "%" : " Token");
    }

    private ChartProbe? RemapProbe(DashboardState next, DashboardLayout layout)
    {
        if (Probe is not { } point || !layout.Plots.Any(p => p.Kind == point.Kind)) return null;
        if (point is { Kind: PlotKind.Device, Locked: true } && State.Device?.HasDailyBuckets == true)
            return next.SelectedDay is { } day ? point with { Index = day.Index } : null;
        var changed = point.Kind switch
        {
            PlotKind.Quota => State.QuotaRange != next.QuotaRange ||
                State.Selection.WindowDurationMinutes != next.Selection.WindowDurationMinutes,
            PlotKind.Device => State.LocalRange != next.LocalRange || State.SelectedModel?.Model != next.SelectedModel?.Model,
            _ => State.CloudRange != next.CloudRange
        };
        if (changed) return null;
        var before = State.Series(point.Kind).Points;
        var after = next.Series(point.Kind).Points;
        if (ReferenceEquals(before, after)) return point;
        if (!point.Locked || before[point.Index].Key is not { } key) return null;
        if (point.Anchor is { } time && next.Device is { } device)
        {
            if (time > device.AsOf.UtcTicks) return null;
            for (var i = after.Count - 1; i >= 0; i--)
                if (time >= after[i].Key) return point with { Index = i };
            return null;
        }
        for (var i = 0; i < after.Count; i++)
            if (after[i].Key == key) return point with { Index = i };
        return null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);

    internal bool HandleKey(Keys key)
    {
        switch (key)
        {
            case Keys.Escape:
                if (Probe != null) SetProbe(null);
                else if (State.Page == DashPage.Device && State.SelectedModel != null) Update(s => s.Filter(null));
                else Hide();
                break;
            case Keys.F5: case Keys.Control | Keys.R: Execute(DashAction.Refresh); break;
            case Keys.Control | Keys.P: Execute(DashAction.Pin); break;
            case Keys.Control | Keys.D1: Execute(DashAction.Overview); break;
            case Keys.Control | Keys.D2: Execute(State.IsGemini ? DashAction.Device : DashAction.Account); break;
            case Keys.Control | Keys.D3 when !State.IsGemini: Execute(DashAction.Device); break;
            case Keys.Tab:
            case Keys.Shift | Keys.Tab:
                StepFocus(key == Keys.Tab ? 1 : -1); break;
            case Keys.Enter or Keys.Space when FocusAction.HasValue:
                Execute(FocusAction.Value); break;
            case Keys.Up or Keys.Down:
                var plots = LayoutMap.Plots.Where(x => State.Series(x.Kind).Points.Count > 0).ToArray();
                if (plots.Length == 0) return false;
                var idx = Array.FindIndex(plots, p => p.Kind == Probe?.Kind);
                var target = idx < 0 ? 0 : (idx + (key == Keys.Down ? 1 : -1) + plots.Length) % plots.Length;
                var kind = plots[target].Kind;
                SetProbe(new(kind, State.Series(kind).Points.Count - 1, true));
                break;
            case Keys.Left or Keys.Right:
                return StepChart(key == Keys.Right ? 1 : -1);
            case Keys.Home or Keys.End when !LayoutMap.TokenDial.IsEmpty:
                var series = LayoutMap.Plots[0].Kind;
                var count = State.Series(series).Points.Count;
                if (count == 0) return false;
                SetProbe(new(series, key == Keys.Home ? 0 : count - 1, true));
                break;
            default: return false;
        }
        return true;
    }

    private bool StepChart(int delta)
    {
        var plot = Probe?.Kind ?? LayoutMap.Plots.FirstOrDefault(x => State.Series(x.Kind).Points.Count > 0)?.Kind;
        if (plot == null) return false;
        var count = State.Series(plot.Value).Points.Count;
        if (count == 0) return false;
        var index = Probe == null ? count - 1 : Math.Clamp(Probe.Index + delta, 0, count - 1);
        SetProbe(new(plot.Value, index, true));
        return true;
    }

    private void StepFocus(int step)
    {
        if (State.SelectedDay == null) SetProbe(null);
        var buttons = LayoutMap.Targets;
        var current = -1;
        for (var i = 0; i < buttons.Count; i++)
            if (buttons[i].Action == FocusAction) { current = i; break; }
        var index = ((current < 0 && step < 0 ? 0 : current) + step + buttons.Count) % buttons.Count;
        var target = buttons[index];
        FocusAction = target.Action;
        if (FocusAction == DashAction.Theme) WarmAlternateCover();
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Focus, index);
        AccessibleDescription = target.Title;
        Invalidate();
    }

    private static string Describe(DashboardState state) => state.Page switch
    {
        DashPage.Account when state.CloudPending => "正在同步日统计",
        DashPage.Account when state.CloudUnavailable => "账号日统计暂不可用",
        DashPage.Account when state.Cloud.Days.Count == 0 => "暂无账号日记录",
        DashPage.Device when state.DeviceState == LoadState.Failed => "无法读取本机记录",
        DashPage.Device when state.DeviceState == LoadState.Loading => "正在汇总本机用量",
        DashPage.Device when state.Device is not { Totals.Responses: > 0 } => "暂无可用的本机记录",
        DashPage.Account => $"账号统计，区间 Token {state.Cloud.Total:N0}",
        DashPage.Device when state.SelectedModel is { } model => $"{model.Model}，区间 Token {model.Totals.Total:N0}",
        DashPage.Device when state.IsGemini => $"本机 Antigravity，区间 Token {state.Device?.Totals.Total:N0}",
        DashPage.Device => $"本机全部账号，区间 Token {state.Device?.Totals.Total:N0}",
        _ => DetailsViewModel.Create(state.Snapshot, state.Status, TimeZoneInfo.Local,
            state.Interval, state.Provider, state.GeminiIssue?.Title()).TooltipText
    };
}
