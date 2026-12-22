using System.Windows.Forms;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

public sealed class SettingsContextMenuControllerTests
{
    [Fact]
    public void ShouldKeepOpen_OnlyForPersistentSettingClicks()
    {
        using var persistent = new ToolStripMenuItem("设置");
        using var action = new ToolStripMenuItem("执行");
        IReadOnlySet<ToolStripItem> persistentItems =
            new HashSet<ToolStripItem> { persistent };

        Assert.True(
            SettingsContextMenuController.ShouldKeepOpen(
                ToolStripDropDownCloseReason.ItemClicked,
                persistent,
                persistentItems));
        Assert.False(
            SettingsContextMenuController.ShouldKeepOpen(
                ToolStripDropDownCloseReason.ItemClicked,
                action,
                persistentItems));
        Assert.False(
            SettingsContextMenuController.ShouldKeepOpen(
                ToolStripDropDownCloseReason.AppClicked,
                persistent,
                persistentItems));
    }
}
