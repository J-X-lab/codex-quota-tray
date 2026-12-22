using CodexQuota.Domain;

namespace CodexQuota.UI;

internal interface ITraySurface : IDisposable
{
    event Action? Toggle;
    void Start(ContextMenuStrip menu);
    void SetIcon(QuotaVisualState state);
    void SetTooltip(string text);
}

internal sealed class TraySurface : ITraySurface
{
    private readonly NotifyIcon _icon = new();
    private Icon? _current;

    public event Action? Toggle;
    public void Start(ContextMenuStrip menu)
    {
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += OnMouseClick;
        _icon.Visible = true;
    }

    private void OnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Toggle?.Invoke();
    }

    public void SetIcon(QuotaVisualState state)
    {
        var icon = TrayIconRenderer.Render(state);
        var previous = _current;
        _current = icon;
        _icon.Icon = icon;
        previous?.Dispose();
    }

    public void SetTooltip(string text) => _icon.Text = text;

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.MouseClick -= OnMouseClick;
        _icon.Dispose();
        _current?.Dispose();
    }
}
