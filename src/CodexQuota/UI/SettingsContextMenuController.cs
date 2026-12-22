namespace CodexQuota.UI;

internal sealed class SettingsContextMenuController : IDisposable
{
    private const int AutoDismissDelayMilliseconds = 1500;
    private readonly ContextMenuStrip _menu;
    private readonly IReadOnlySet<ToolStripItem> _persistentItems;
    private readonly System.Windows.Forms.Timer _dismissTimer;
    private readonly List<ToolStripDropDown> _dropDowns = [];
    private readonly List<ToolStripItem> _items = [];
    private ToolStripItem? _lastClickedItem;
    private bool _disposed;

    internal SettingsContextMenuController(
        ContextMenuStrip menu,
        IReadOnlySet<ToolStripItem> persistentItems)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(persistentItems);
        _menu = menu;
        _persistentItems = persistentItems;
        _dismissTimer = new System.Windows.Forms.Timer
        {
            Interval = AutoDismissDelayMilliseconds
        };
        _dismissTimer.Tick += OnDismissTimerTick;
        Attach(menu);
        foreach (var item in menu.Items.OfType<ToolStripDropDownItem>())
        {
            AttachDescendants(item);
        }

        AttachItems(menu.Items);
    }

    internal static bool ShouldKeepOpen(
        ToolStripDropDownCloseReason closeReason,
        ToolStripItem? clickedItem,
        IReadOnlySet<ToolStripItem> persistentItems) =>
        closeReason == ToolStripDropDownCloseReason.ItemClicked &&
        clickedItem is not null &&
        persistentItems.Contains(clickedItem);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dismissTimer.Stop();
        _dismissTimer.Tick -= OnDismissTimerTick;
        _dismissTimer.Dispose();
        foreach (var dropDown in _dropDowns)
        {
            dropDown.Opened -= OnDropDownOpened;
            dropDown.Closed -= OnDropDownClosed;
            dropDown.Closing -= OnDropDownClosing;
            dropDown.ItemClicked -= OnItemClicked;
            dropDown.MouseEnter -= OnMouseEnter;
            dropDown.MouseLeave -= OnMouseLeave;
        }

        _dropDowns.Clear();
        foreach (var item in _items)
        {
            item.MouseDown -= OnItemMouseDown;
        }

        _items.Clear();
    }

    private void AttachDescendants(ToolStripDropDownItem parent)
    {
        Attach(parent.DropDown);
        foreach (var child in parent.DropDownItems.OfType<ToolStripDropDownItem>())
        {
            AttachDescendants(child);
        }
    }

    private void Attach(ToolStripDropDown dropDown)
    {
        if (_dropDowns.Contains(dropDown))
        {
            return;
        }

        _dropDowns.Add(dropDown);
        dropDown.Opened += OnDropDownOpened;
        dropDown.Closed += OnDropDownClosed;
        dropDown.Closing += OnDropDownClosing;
        dropDown.ItemClicked += OnItemClicked;
        dropDown.MouseEnter += OnMouseEnter;
        dropDown.MouseLeave += OnMouseLeave;
    }

    private void AttachItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            _items.Add(item);
            item.MouseDown += OnItemMouseDown;
            if (item is ToolStripDropDownItem dropDownItem)
            {
                AttachItems(dropDownItem.DropDownItems);
            }
        }
    }

    // Keyboard navigation never enters the menu with the pointer.
    // Arm dismissal only when the pointer actually leaves.
    private void OnDropDownOpened(object? sender, EventArgs eventArgs) =>
        _dismissTimer.Stop();

    private void OnDropDownClosed(object? sender, ToolStripDropDownClosedEventArgs eventArgs)
    {
        if (!_menu.Visible)
        {
            _dismissTimer.Stop();
            _lastClickedItem = null;
        }
    }

    private void OnDropDownClosing(
        object? sender,
        ToolStripDropDownClosingEventArgs eventArgs)
    {
        if (ShouldKeepOpen(eventArgs.CloseReason, _lastClickedItem, _persistentItems))
        {
            eventArgs.Cancel = true;
            _dismissTimer.Stop();
            return;
        }

        if (ReferenceEquals(sender, _menu))
        {
            _dismissTimer.Stop();
        }
    }

    private void OnItemClicked(object? sender, ToolStripItemClickedEventArgs eventArgs) =>
        _lastClickedItem = eventArgs.ClickedItem;

    private void OnItemMouseDown(object? sender, MouseEventArgs eventArgs)
    {
        if (eventArgs.Button == MouseButtons.Left && sender is ToolStripItem item)
        {
            _lastClickedItem = item;
        }
    }

    private void OnMouseEnter(object? sender, EventArgs eventArgs) =>
        _dismissTimer.Stop();

    private void OnMouseLeave(object? sender, EventArgs eventArgs) =>
        RestartDismissTimer();

    private void RestartDismissTimer()
    {
        _dismissTimer.Stop();
        _dismissTimer.Start();
    }

    private void OnDismissTimerTick(object? sender, EventArgs eventArgs)
    {
        _dismissTimer.Stop();
        if (_menu.Visible)
        {
            _menu.Close(ToolStripDropDownCloseReason.CloseCalled);
        }
    }
}
