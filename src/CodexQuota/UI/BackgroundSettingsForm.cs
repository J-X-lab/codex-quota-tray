using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

public sealed class BackgroundSettingsForm : Form
{
    private sealed class BackgroundPreviewPanel : Control
    {
        public Image? Image { get; set; }

        public int OverlayPercent { get; set; }

        public ResolvedTheme Theme { get; set; }

        public BackgroundPreviewPanel()
        {
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            ThemePalette themePalette = ThemePalette.For(Theme);
            DetailsCardBackground.Draw(e.Graphics, base.ClientRectangle, Image, OverlayPercent, themePalette.Background, themePalette.OverlayColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ThemePalette themePalette = ThemePalette.For(Theme);
            using Font font = new Font("Segoe UI", 8f);
            using Font font2 = new Font("Segoe UI", 22f, FontStyle.Bold);
            using SolidBrush brush = new SolidBrush(themePalette.MutedText);
            using SolidBrush brush2 = new SolidBrush(Color.FromArgb(22, 163, 74));
            using SolidBrush brush3 = new SolidBrush(themePalette.Track);
            using SolidBrush brush4 = new SolidBrush(Color.FromArgb(22, 163, 74));
            e.Graphics.DrawString("Codex 主额度", font, brush, 16f, 12f);
            e.Graphics.DrawString("80%", font2, brush2, 14f, 32f);
            e.Graphics.FillRectangle(brush3, 16, 82, base.Width - 32, 7);
            e.Graphics.FillRectangle(brush4, 16, 82, (base.Width - 32) * 4 / 5, 7);
            ControlPaint.DrawBorder(e.Graphics, base.ClientRectangle, themePalette.Border, ButtonBorderStyle.Solid);
        }
    }

    private readonly BackgroundSettingsService _service;

    private readonly BackgroundPreviewPanel _previewPanel;

    private readonly Label _imageStatusLabel;

    private readonly Label _overlayValueLabel;

    private readonly TrackBar _overlayTrackBar;

    private readonly ResolvedTheme _theme;

    private Image? _previewImage;

    private string? _selectedImagePath;

    private bool _clearImage;

    public BackgroundSettingsForm(BackgroundSettingsService service, ResolvedTheme theme = ResolvedTheme.Light)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _theme = theme;
        _previewImage = service.LoadImage();
        base.AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.White;
        base.ClientSize = new Size(388, 366);
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        base.FormBorderStyle = FormBorderStyle.FixedDialog;
        base.MaximizeBox = false;
        base.MinimizeBox = false;
        base.ShowInTaskbar = false;
        base.StartPosition = FormStartPosition.CenterScreen;
        Text = "背景图设置";
        base.TopMost = true;
        _imageStatusLabel = CreateLabel(service.HasImage ? "当前背景：已设置" : "当前背景：未设置", new Point(18, 14), new Size(352, 22));
        _previewPanel = new BackgroundPreviewPanel
        {
            Image = _previewImage,
            Location = new Point(18, 42),
            OverlayPercent = service.OverlayPercent,
            Theme = theme,
            Size = new Size(352, 150)
        };
        Button button = CreateButton("选择图片…", new Point(18, 206), new Size(104, 30), SelectImage);
        Button button2 = CreateButton("清除图片", new Point(132, 206), new Size(88, 30), ClearImage);
        _overlayValueLabel = CreateLabel($"{GetOverlayName(theme)}蒙层 {service.OverlayPercent}%", new Point(18, 248), new Size(352, 22));
        _overlayTrackBar = new TrackBar
        {
            AutoSize = false,
            LargeChange = 10,
            Location = new Point(18, 271),
            Maximum = 100,
            Minimum = 0,
            SmallChange = 1,
            TickFrequency = 10,
            Value = service.OverlayPercent,
            Size = new Size(352, 38)
        };
        _overlayTrackBar.ValueChanged += delegate
        {
            UpdateOverlayPreview();
        };
        Button button3 = CreateButton("取消", new Point(192, 320), new Size(82, 30), delegate
        {
            Close();
        });
        button3.DialogResult = DialogResult.Cancel;
        Button button4 = CreateButton("保存", new Point(288, 320), new Size(82, 30), SaveSettings);
        base.Controls.AddRange(new Control[8] { _imageStatusLabel, _previewPanel, button, button2, _overlayValueLabel, _overlayTrackBar, button3, button4 });
        base.AcceptButton = button4;
        base.CancelButton = button3;
        ThemeStyler.ApplyDialog(this, theme);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _previewImage?.Dispose();
            _previewImage = null;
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
        Button button = new Button();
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
            using Image original = Image.FromFile(openFileDialog.FileName);
            Bitmap next = new Bitmap(original);
            ReplacePreviewImage(next);
            _selectedImagePath = openFileDialog.FileName;
            _clearImage = false;
            _imageStatusLabel.Text = "当前背景：" + Path.GetFileName(openFileDialog.FileName);
        }
        catch
        {
            MessageBox.Show(this, "无法读取这张图片，请选择有效的 PNG、JPG 或 BMP 文件。", "背景图设置", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
    }

    private void ClearImage(object? sender, EventArgs eventArgs)
    {
        ReplacePreviewImage(null);
        _selectedImagePath = null;
        _clearImage = true;
        _imageStatusLabel.Text = "当前背景：未设置";
    }

    private void UpdateOverlayPreview()
    {
        _overlayValueLabel.Text = $"{GetOverlayName(_theme)}蒙层 {_overlayTrackBar.Value}%";
        _previewPanel.OverlayPercent = _overlayTrackBar.Value;
        _previewPanel.Invalidate();
    }

    private void SaveSettings(object? sender, EventArgs eventArgs)
    {
        try
        {
            if (_selectedImagePath != null)
            {
                _service.SetImage(_selectedImagePath);
            }
            else if (_clearImage)
            {
                _service.ClearImage();
            }
            _service.SetOverlayPercent(_overlayTrackBar.Value);
            base.DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            MessageBox.Show(this, "背景设置保存失败，请检查图片文件和本地存储权限。", "背景图设置", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
        }
    }

    private void ReplacePreviewImage(Image? next)
    {
        Image? previewImage = _previewImage;
        _previewImage = next;
        _previewPanel.Image = next;
        _previewPanel.Invalidate();
        previewImage?.Dispose();
    }

    private static string GetOverlayName(ResolvedTheme theme)
    {
        if (theme != ResolvedTheme.Dark)
        {
            return "白色";
        }
        return "黑色";
    }
}
