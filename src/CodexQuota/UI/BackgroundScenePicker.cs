using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class BackgroundSettingsForm
{
    private readonly List<(RadioButton Button, CoverScene? Scene)> _sources = [];
    private CheckBox? _shadow;
    private CoverScene? SelectedSource => _previewPanel.UsingDefault ? _scene : null;

    private void ConfigureSources(int actionsY)
    {
        AddSource("静态山景", CoverScene.Default);
        AddSource("动态山景", CoverScene.Valley);
        AddSource("动态海景", CoverScene.PaperTide);
        AddSource("自选图片", null);

        _shadow = new ShadowSwitch
        {
            Text = "文字阴影",
            AccessibleDescription = "在动态山景或海景的额度数字和文字下方显示柔和渐变",
            Location = new(18, actionsY), Size = new(176, 30),
            Checked = _previewPanel.ShowTextShadow
        };
        _shadow.CheckedChanged += (_, _) =>
        {
            if (!_shadow.Enabled) return;
            _previewPanel.ShowTextShadow = _shadow.Checked;
            _previewPanel.Invalidate();
        };
        Controls.Add(_shadow);

        void AddSource(string label, CoverScene? scene)
        {
            var button = new RadioButton
            {
                Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
                Text = label, TextAlign = ContentAlignment.MiddleCenter,
                Location = new(18 + 94 * _sources.Count, 14), Size = new(86, 32),
                UseVisualStyleBackColor = false
            };
            if (scene == null)
                button.Click += (_, _) =>
                {
                    if (_custom == null) SelectImage(button, EventArgs.Empty);
                };
            button.CheckedChanged += (_, _) =>
            {
                if (button.Checked && scene != SelectedSource)
                    ShowSource(scene, _previewPanel.Placement);
            };
            _sources.Add((button, scene));
            Controls.Add(button);
        }
    }

    // Keep the saved or newly picked picture available while comparing the built-in scenes.
    private void ShowSource(CoverScene? source, CoverPlacement position)
    {
        var old = _builtIn;
        if (source is { } scene) _scene = scene;
        _builtIn = source == null ? null : DefaultImage(_previewPanel.Theme, _previewPanel.Dual);
        _previewPanel.Scene = _scene;
        _previewPanel.SetImage(PreviewImage, position, _builtIn != null);
        SyncSource();
        old?.Dispose();
    }

    private void SyncSource()
    {
        var unavailable = _custom == null && _change == BackgroundChange.Keep && _service.HasImage;
        _imageStatusLabel.Text = _builtIn != null ? DefaultLabel(_previewPanel.Theme, unavailable) :
            _custom != null ? $"当前背景：{_customName}" :
            unavailable ? "原图不可用，可更换或清除" : "当前背景：未设置";
        _clearButton.Enabled = unavailable || (_custom != null && _builtIn == null);
        _overlayTrackBar.Enabled = PreviewImage != null;
        if (_shadow == null) return;
        foreach (var (button, scene) in _sources)
        {
            // With no picture yet, open the file picker without changing the current selection on cancel.
            button.AutoCheck = scene != null || _custom != null;
            button.Checked = scene == SelectedSource;
        }
        _shadow.Enabled = SelectedSource is CoverScene.Valley or CoverScene.PaperTide;
        _shadow.Checked = _shadow.Enabled && _previewPanel.ShowTextShadow;
        StyleSources(_previewPanel.Theme);
    }

    private void ApplyColors(ResolvedTheme theme)
    {
        ThemeStyler.ApplyDialog(this, theme);
        if (_previewPanel.Classic) return;
        StyleSources(theme);
        if (AcceptButton is Button save)
        {
            var colors = DashboardColors.For(theme);
            save.BackColor = save.FlatAppearance.BorderColor = colors.Accent;
            save.ForeColor = colors.Canvas;
        }
    }

    private void StyleSources(ResolvedTheme theme)
    {
        var colors = DashboardColors.For(theme);
        foreach (var (button, _) in _sources)
        {
            button.BackColor = colors.Soft;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.CheckedBackColor = colors.Accent;
            button.FlatAppearance.MouseOverBackColor = button.Checked ? colors.Accent : colors.Hover;
            button.FlatAppearance.MouseDownBackColor = colors.Accent;
            button.ForeColor = button.Checked ? colors.Canvas : colors.Text;
        }
    }

    // Retain the native check box's keyboard, focus and accessibility behavior.
    private sealed class ShadowSwitch : CheckBox
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Height == 0) return;
            // The owner-drawn check box can receive a buffer last used by a sibling control.
            e.Graphics.Clear(BackColor);
            var colors = BackColor.GetBrightness() < .5f ? DashboardColors.DarkTheme : DashboardColors.LightTheme;
            using (var d = new DashCanvas(e.Graphics, colors, Height / 30f))
            {
                var track = !Enabled ? colors.Soft : Checked ? colors.Accent : colors.Muted;
                d.Round(new(0, 6, 32, 18), 9, track);
                d.Dot(Checked ? 23 : 9, 15, 6, Enabled ? colors.Canvas : colors.Muted);
                d.Label(Text, 41, 0, 59, 30, 12, Enabled ? colors.Primary : colors.Muted);
                if (!Enabled) d.Label("仅动态场景", 101, 0, 74, 30, 11, colors.Muted);
            }
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1));
        }
    }

    private sealed class EditorButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled)
            {
                base.OnPaint(e);
                return;
            }
            var colors = BackColor.GetBrightness() < .5f ? DashboardColors.DarkTheme : DashboardColors.LightTheme;
            using var brush = new SolidBrush(colors.Muted);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            e.Graphics.Clear(BackColor);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, FlatAppearance.BorderColor, ButtonBorderStyle.Solid);
            e.Graphics.DrawString(Text, Font, brush, ClientRectangle, format);
        }
    }
}
