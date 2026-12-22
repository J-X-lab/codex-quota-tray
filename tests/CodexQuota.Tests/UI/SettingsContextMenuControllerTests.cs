using System.Windows.Forms;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class SettingsContextMenuControllerTests
{
    [Fact]
    public void OpeningMenusByKeyboardDoesNotArmThePointerDismissTimer()
    {
        DashboardFormTests.Sta(() =>
        {
            using var menu = new ContextMenuStrip();
            var group = new ToolStripMenuItem("外观");
            group.DropDownItems.Add("主题");
            menu.Items.Add(group);
            using var controller = new SettingsContextMenuController(menu, new HashSet<ToolStripItem>());
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var timer = (System.Windows.Forms.Timer)typeof(SettingsContextMenuController)
                .GetField("_dismissTimer", flags)!.GetValue(controller)!;
            var opened = typeof(ToolStripDropDown).GetMethod("OnOpened", flags)!;
            opened.Invoke(menu, [EventArgs.Empty]);
            Assert.False(timer.Enabled);
            typeof(Control).GetMethod("OnMouseLeave", flags)!.Invoke(menu, [EventArgs.Empty]);
            Assert.True(timer.Enabled);
            opened.Invoke(group.DropDown, [EventArgs.Empty]);
            Assert.False(timer.Enabled);
        });
    }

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
