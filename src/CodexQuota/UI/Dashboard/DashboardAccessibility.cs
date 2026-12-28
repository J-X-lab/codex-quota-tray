namespace CodexQuota.UI.Dashboard;

internal sealed partial class DashboardForm
{
    private bool HasScale => _fit.Scale > 0;
    protected override AccessibleObject CreateAccessibilityInstance() => new PanelAccessible(this);

    private sealed class PanelAccessible(DashboardForm form) : ControlAccessibleObject(form)
    {
        public override int GetChildCount() => form.LayoutMap.Targets.Count;
        public override AccessibleObject? GetChild(int index) =>
            (uint)index < (uint)GetChildCount() ? new ButtonAccessible(form, this, form.LayoutMap.Targets[index]) : null;

        public override AccessibleObject? GetFocused() => form.FocusAction is { } focus ?
            Find(focus) : null;

        private AccessibleObject? Find(DashAction key)
        {
            for (var i = 0; i < GetChildCount(); i++)
                if (form.LayoutMap.Targets[i].Action == key) return GetChild(i);
            return null;
        }

        public override AccessibleObject? HitTest(int x, int y)
        {
            if (form.Visible && form.HasScale &&
                form.LayoutMap.Hit(form.ToLogical(form.PointToClient(new(x, y)))) is { } target)
                return Find(target.Action);
            return base.HitTest(x, y);
        }
    }

    private sealed class ButtonAccessible(DashboardForm form, PanelAccessible panel, DashTarget original) : AccessibleObject
    {
        private DashTarget? Target => form.Visible && !form.IsDisposed
            ? form.LayoutMap.Targets.FirstOrDefault(t => t.Action == original.Action &&
                (t.Action < DashAction.ModelFirst || t.Title == original.Title)) : null;

        public override AccessibleObject Parent => panel;
        public override AccessibleRole Role => AccessibleRole.PushButton;
        public override string? Name { get => Target?.Title ?? original.Title; set { } }
        public override string DefaultAction => "按下";
        public override Rectangle Bounds => Target is { } item ?
            form.RectangleToScreen(form.ToClient(item.Bounds)) : Rectangle.Empty;
        public override string? KeyboardShortcut => original.Action switch
        {
            DashAction.Overview => "Ctrl+1",
            DashAction.Account => "Ctrl+2",
            DashAction.Device => form.State.IsGemini ? "Ctrl+2" : "Ctrl+3",
            DashAction.Pin => "Ctrl+P",
            DashAction.Refresh => "F5",
            DashAction.Close => "Esc",
            _ => null
        };
        public override AccessibleStates State
        {
            get
            {
                if (Target is not { } target) return AccessibleStates.Invisible | AccessibleStates.Unavailable;
                var state = AccessibleStates.Focusable;
                if (target.Selected) state |= AccessibleStates.Selected | AccessibleStates.Pressed;
                if (target.Action == form.FocusAction) state |= AccessibleStates.Focused;
                if (target.Action == DashAction.Refresh && (!form.State.Refreshable || form.State.Busy))
                    state |= AccessibleStates.Unavailable;
                return state;
            }
        }

        public override void DoDefaultAction()
        {
            if (form.IsDisposed || !form.IsHandleCreated) return;
            if (form.InvokeRequired) { form.BeginInvoke(DoDefaultAction); return; }
            if (Target != null) form.Execute(original.Action);
        }
    }
}
