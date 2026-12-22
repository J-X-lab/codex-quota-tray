using System.Security;
using CodexQuota.SystemIntegration;
using Microsoft.Win32;

namespace CodexQuota.UI;

public enum ResolvedTheme
{
    Light,
    Dark
}

internal sealed record ThemePalette(
    Color Background,
    Color Surface,
    Color PrimaryText,
    Color SecondaryText,
    Color MutedText,
    Color Border,
    Color Track,
    Color ChartGrid,
    Color OverlayColor,
    Color MenuSelection)
{
    internal static ThemePalette For(ResolvedTheme theme) => theme switch
    {
        ResolvedTheme.Dark => new ThemePalette(
            Color.FromArgb(17, 24, 39),
            Color.FromArgb(31, 41, 55),
            Color.FromArgb(243, 244, 246),
            Color.FromArgb(203, 213, 225),
            Color.FromArgb(148, 163, 184),
            Color.FromArgb(71, 85, 105),
            Color.FromArgb(51, 65, 85),
            Color.FromArgb(71, 85, 105),
            Color.Black,
            Color.FromArgb(51, 65, 85)),
        _ => new ThemePalette(
            Color.White,
            Color.FromArgb(248, 250, 252),
            Color.FromArgb(23, 32, 51),
            Color.FromArgb(75, 85, 99),
            Color.FromArgb(100, 116, 139),
            Color.FromArgb(209, 217, 228),
            Color.FromArgb(226, 232, 240),
            Color.FromArgb(203, 213, 225),
            Color.White,
            Color.FromArgb(226, 232, 240))
    };
}

public static class ThemeResolver
{
    private const string PersonalizeKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static ResolvedTheme Resolve(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Light => ResolvedTheme.Light,
        AppThemeMode.Dark => ResolvedTheme.Dark,
        _ => IsSystemDarkMode() ? ResolvedTheme.Dark : ResolvedTheme.Light
    };

    internal static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                PersonalizeKeyPath,
                writable: false);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}

internal static class ThemeStyler
{
    internal static void ApplyDialog(Form form, ResolvedTheme theme)
    {
        var palette = ThemePalette.For(theme);
        form.BackColor = palette.Background;
        form.ForeColor = palette.PrimaryText;
        ApplyChildren(form, palette);
    }

    internal static void ApplyMenu(ContextMenuStrip menu, ResolvedTheme theme)
    {
        var palette = ThemePalette.For(theme);
        menu.BackColor = palette.Surface;
        menu.ForeColor = palette.PrimaryText;
        menu.Renderer = new ToolStripProfessionalRenderer(new ThemeColorTable(palette));
        ApplyMenuItems(menu.Items, palette);
    }

    private static void ApplyChildren(Control parent, ThemePalette palette)
    {
        foreach (Control control in parent.Controls)
        {
            switch (control)
            {
                case Label label when !IsErrorColor(label.ForeColor):
                    label.ForeColor = label.Font.Bold
                        ? palette.PrimaryText
                        : palette.SecondaryText;
                    break;
                case Button button:
                    button.UseVisualStyleBackColor = false;
                    button.FlatStyle = FlatStyle.Flat;
                    button.BackColor = palette.Surface;
                    button.ForeColor = palette.PrimaryText;
                    button.FlatAppearance.BorderColor = palette.Border;
                    break;
                case TrackBar trackBar:
                    trackBar.BackColor = palette.Background;
                    trackBar.ForeColor = palette.PrimaryText;
                    break;
                case DateTimePicker picker:
                    picker.CalendarMonthBackground = palette.Surface;
                    picker.CalendarForeColor = palette.PrimaryText;
                    picker.BackColor = palette.Surface;
                    picker.ForeColor = palette.PrimaryText;
                    break;
            }

            ApplyChildren(control, palette);
        }
    }

    private static void ApplyMenuItems(ToolStripItemCollection items, ThemePalette palette)
    {
        foreach (ToolStripItem item in items)
        {
            item.BackColor = palette.Surface;
            item.ForeColor = palette.PrimaryText;
            if (item is ToolStripMenuItem menuItem)
            {
                ApplyMenuItems(menuItem.DropDownItems, palette);
            }
        }
    }

    private static bool IsErrorColor(Color color) =>
        color.R >= 180 && color.G < 100 && color.B < 100;

    private sealed class ThemeColorTable(ThemePalette palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.Surface;
        public override Color ImageMarginGradientBegin => palette.Surface;
        public override Color ImageMarginGradientMiddle => palette.Surface;
        public override Color ImageMarginGradientEnd => palette.Surface;
        public override Color MenuBorder => palette.Border;
        public override Color MenuItemBorder => palette.Border;
        public override Color MenuItemSelected => palette.MenuSelection;
        public override Color MenuItemSelectedGradientBegin => palette.MenuSelection;
        public override Color MenuItemSelectedGradientEnd => palette.MenuSelection;
        public override Color MenuItemPressedGradientBegin => palette.MenuSelection;
        public override Color MenuItemPressedGradientMiddle => palette.MenuSelection;
        public override Color MenuItemPressedGradientEnd => palette.MenuSelection;
        public override Color SeparatorDark => palette.Border;
        public override Color SeparatorLight => palette.Border;
        public override Color CheckBackground => palette.MenuSelection;
        public override Color CheckSelectedBackground => palette.MenuSelection;
        public override Color CheckPressedBackground => palette.MenuSelection;
    }
}
