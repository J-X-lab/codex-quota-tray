using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI.Dashboard;

namespace CodexQuota.UI;

public sealed partial class BackgroundSettingsForm : Form
{
    private readonly BackgroundSettingsService _service;
    private readonly AppSettingsService? _settings;
    private CoverScene _scene;

    private readonly BackgroundPreviewPanel _previewPanel;

    private readonly Label _imageStatusLabel;

    private readonly Label _overlayValueLabel;

    private readonly TrackBar _overlayTrackBar;

    private readonly Button _clearButton;
    private string _overlayLabel;

    private Image? _builtIn;
    private Image? _custom;
    private string _customName = "自选图片";
    private Image? PreviewImage => _builtIn ?? _custom;
    private BackgroundChange _change;

    private static string OverlayLabel(bool classic, ResolvedTheme theme) =>
        !classic ? "封面暗度" : theme == ResolvedTheme.Dark ? "黑色蒙层" : "白色蒙层";

    private string DefaultLabel(ResolvedTheme theme, bool unavailable = false)
    {
        var name = _scene switch
        {
            CoverScene.PaperTide => "鲸与灯塔",
            CoverScene.Valley => "暮光山谷",
            _ => theme == ResolvedTheme.Light ? "晨光山景" : "落日山景"
        };
        return unavailable ? $"原图不可用，显示{name}" : $"默认背景：{name}";
    }

    public BackgroundSettingsForm(BackgroundSettingsService service, ResolvedTheme theme = ResolvedTheme.Light,
        bool classicLayout = false, bool dualWindow = false, CoverScene scene = CoverScene.Default,
        QuotaStyle quotaStyle = QuotaStyle.AnimatedRing, AppSettingsService? settings = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        SuspendLayout();
        _service = service;
        _settings = settings;
        _scene = classicLayout ? CoverScene.Default : settings?.Scene ?? scene;
        _overlayLabel = OverlayLabel(classicLayout, theme);
        var initialValue = classicLayout ? service.OverlayPercent : service.CoverDarkness;
        var card = DashboardLayout.OverviewSize(dualWindow);
        var width = classicLayout ? 352 : card.Width;
        var height = classicLayout ? 150 : card.Height + 12;
        var sourceHeight = classicLayout ? 0 : 42;
        var row = height + 56 + sourceHeight;
        var actionsY = row + (classicLayout ? 114 : 153);
        _custom = service.LoadImage();
        var usingDefault = !classicLayout && (_custom == null || settings?.UseCustomCover == false);
        if (usingDefault) _builtIn = DefaultImage(theme, dualWindow);
        ConfigureWindow(classicLayout, new(width + 36, actionsY + 46));
        _imageStatusLabel = CreateLabel("", new(18, 12 + sourceHeight), new(classicLayout ? width : 193, 22));
        _previewPanel = new BackgroundPreviewPanel
        {
            Location = new(18, 42 + sourceHeight),
            OverlayPercent = initialValue,
            Theme = theme,
            Classic = classicLayout,
            Scene = _scene,
            Dual = dualWindow,
            QuotaStyle = settings?.QuotaStyle ?? quotaStyle,
            ShowTextShadow = settings?.ShowTextShadow ?? true,
            AccessibleName = classicLayout ? "背景预览" : "封面预览",
            AccessibleDescription = classicLayout ? "" : "拖动图片调整位置，滚轮缩放。方向键微调，按住 Shift 快速移动。",
            Size = new(width, height)
        };
        _previewPanel.SetImage(PreviewImage, service.Placement, usingDefault);
        var select = CreateButton("选择图片…", new(18, row), new(104, 30), SelectImage);
        _clearButton = CreateButton(classicLayout ? "清除图片" : "恢复默认", new(132, row), new(88, 30), ClearImage);
        Controls.AddRange([_imageStatusLabel, _previewPanel, select, _clearButton]);
        if (!classicLayout)
        {
            ConfigureSources(actionsY);
            ConfigurePosition(row);
        }
        var y = row + (classicLayout ? 42 : 93);
        _overlayValueLabel = CreateLabel($"{_overlayLabel} {initialValue}%", new(18, y), new(110, 24));
        _overlayTrackBar = CreateSlider(_overlayLabel, 0, 100, initialValue,
            new(classicLayout ? 18 : 126, classicLayout ? y + 23 : y - 2), classicLayout ? width : 260);
        _overlayTrackBar.ValueChanged += (_, _) => UpdateOverlayPreview();
        Controls.AddRange([_overlayValueLabel, _overlayTrackBar]);
        ConfigureActions(actionsY);
        ApplyColors(theme);
        SyncSource();
        ResumeLayout(true);
    }

    private Bitmap DefaultImage(ResolvedTheme theme, bool dual) => _scene switch
    {
        CoverScene.PaperTide => PaperTideScene.Still(DateTimeOffset.Now, dual),
        CoverScene.Valley => ValleyScene.Render(DateTimeOffset.Now, dual),
        _ => BackgroundSettingsService.LoadDefaultCover(theme == ResolvedTheme.Light)
    };

    internal void ApplyTheme(ResolvedTheme theme)
    {
        if (IsDisposed || Disposing || theme == _previewPanel.Theme) return;
        _previewPanel.Theme = theme;
        if (_previewPanel.UsingDefault && _scene == CoverScene.Default)
            ShowSource(_scene, _previewPanel.Placement);
        _overlayLabel = OverlayLabel(_previewPanel.Classic, theme);
        _overlayTrackBar.AccessibleName = _overlayLabel;
        UpdateOverlayPreview();
        ApplyColors(theme);
    }

    private void ConfigureWindow(bool classic, Size clientSize)
    {
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = clientSize;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = classic ? "背景图设置" : "背景图设置 · 顶部封面";
        TopMost = true;
    }

    private void ConfigurePosition(int y)
    {
        var hint = CreateLabel("", new(213, _imageStatusLabel.Top), new(173, 22));
        hint.TextAlign = ContentAlignment.MiddleRight;
        var reset = CreateButton("恢复居中", new(294, y), new(92, 30), (_, _) => _previewPanel.ResetPosition());
        reset.AccessibleDescription = "将图片恢复到居中位置并重置为 100% 缩放";
        var value = CreateLabel("", new(18, y + 47), new(110, 24));
        var scale = CreateSlider("封面缩放", CoverPlacement.MinZoom, CoverPlacement.MaxZoom,
            _previewPanel.Placement.Zoom, new(126, y + 45), 260);

        void Sync()
        {
            var position = _previewPanel.Placement;
            scale.Enabled = PreviewImage != null;
            reset.Enabled = PreviewImage != null && position != CoverPlacement.Center;
            scale.Value = position.Zoom;
            value.Text = $"封面缩放 {position.Zoom}%";
            hint.Text = position.Zoom == 100 ? "滚轮缩放  ·  拖动定位" : "拖动定位  ·  方向键微调";
        }
        _previewPanel.PlacementChanged += Sync;
        scale.ValueChanged += (_, _) => _previewPanel.SetZoom(scale.Value);
        Controls.AddRange([hint, reset, value, scale]);
        Sync();
    }

    private TrackBar CreateSlider(string label, int min, int max, int initial, Point location, int width) =>
        new()
        {
            AutoSize = false,
            Enabled = PreviewImage != null,
            AccessibleName = label,
            LargeChange = 10,
            SmallChange = 1,
            Location = location,
            Minimum = min,
            Maximum = max,
            TickStyle = _previewPanel.Classic ? TickStyle.BottomRight : TickStyle.None,
            TickFrequency = 10,
            Value = initial,
            Size = new(width, 36)
        };

    private void ConfigureActions(int y)
    {
        var cancel = CreateButton("取消", new(ClientSize.Width - 196, y), new(82, 30), (_, _) => Close());
        cancel.DialogResult = DialogResult.Cancel;
        var save = CreateButton("保存", new(ClientSize.Width - 100, y), new(82, 30), SaveSettings);
        Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _builtIn?.Dispose();
            _builtIn = null;
            _custom?.Dispose();
            _custom = null;
        }
        base.Dispose(disposing);
    }

    private static Label CreateLabel(string text, Point location, Size size)
    {
        return new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            ForeColor = Color.FromArgb(55, 65, 81),
            Location = location,
            Size = size,
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static Button CreateButton(string text, Point location, Size size, EventHandler onClick)
    {
        var button = new EditorButton();
        button.Location = location;
        button.Size = size;
        button.Text = text;
        button.UseVisualStyleBackColor = true;
        button.Click += onClick;
        return button;
    }

    private void SelectImage(object? sender, EventArgs eventArgs)
    {
        using OpenFileDialog openFileDialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp|PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg|BMP 图片|*.bmp",
            RestoreDirectory = true,
            Title = "选择卡片背景图"
        };
        if (openFileDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        try
        {
            PreviewFile(openFileDialog.FileName);
        }
        catch
        {
            MessageBox.Show(this, "无法读取这张图片，请选择有效的 PNG、JPG 或 BMP 文件。", "背景图设置", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
    }

    private void ClearImage(object? sender, EventArgs eventArgs)
    {
        var classic = _previewPanel.Classic;
        var old = _custom;
        _custom = null;
        _change = BackgroundChange.RestoreDefault;
        ShowSource(classic ? null : _scene, CoverPlacement.Center);
        old?.Dispose();
        _overlayTrackBar.Value = classic ? _service.OverlayPercent : _service.CoverDarkness;
    }

    private void UpdateOverlayPreview()
    {
        _overlayValueLabel.Text = $"{_overlayLabel} {_overlayTrackBar.Value}%";
        _previewPanel.OverlayPercent = _overlayTrackBar.Value;
        _previewPanel.Invalidate();
    }

    private void SaveSettings(object? sender, EventArgs eventArgs)
    {
        try
        {
            // The user may have picked a photo and then selected a built-in scene for display.
            void SaveImage() => _service.SaveBackground(_change == BackgroundChange.Replace ? _custom : PreviewImage,
                _change, _previewPanel.Classic, _overlayTrackBar.Value, _previewPanel.Placement);
            if (_settings == null || _previewPanel.Classic) SaveImage();
            else _settings.SaveCover(_scene, _previewPanel.ShowTextShadow, _custom == null || SelectedSource == null, SaveImage);
            base.DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            MessageBox.Show(this, "背景设置保存失败，请检查图片文件和本地存储权限。", "背景图设置", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
    }

    internal void PreviewFile(string path)
    {
        var old = _custom;
        _custom = BackgroundSettingsService.PrepareImage(path);
        _customName = Path.GetFileName(path);
        _change = BackgroundChange.Replace;
        ShowSource(null, CoverPlacement.Center);
        old?.Dispose();
    }
}
