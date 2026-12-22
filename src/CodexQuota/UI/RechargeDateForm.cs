using CodexQuota.SystemIntegration;

namespace CodexQuota.UI;

public sealed class RechargeDateForm : Form
{
    private readonly SubscriptionDateService _service;
    private readonly DateTimePicker _datePicker;
    private readonly Label _errorLabel;

    public RechargeDateForm(
        SubscriptionDateService service,
        ResolvedTheme theme = ResolvedTheme.Light)
    {
        _service = service;
        AcceptButton = CreateButton("保存", new Point(224, 112), SaveRechargeDate);
        CancelButton = CreateButton("取消", new Point(142, 112));
        CancelButton.DialogResult = DialogResult.Cancel;

        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.White;
        ClientSize = new Size(320, 164);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "设置充值日期";
        TopMost = true;

        var caption = new Label
        {
            AutoSize = false,
            ForeColor = Color.FromArgb(55, 65, 81),
            Location = new Point(18, 16),
            Size = new Size(284, 20),
            Text = "最近一次充值日期"
        };
        _datePicker = new DateTimePicker
        {
            CustomFormat = "yyyy-MM-dd",
            Format = DateTimePickerFormat.Custom,
            Location = new Point(18, 42),
            Size = new Size(284, 25),
            Value = GetInitialPickerValue(service.RechargeDate)
        };
        _errorLabel = new Label
        {
            AutoSize = false,
            ForeColor = Color.FromArgb(220, 38, 38),
            Location = new Point(18, 75),
            Size = new Size(284, 20),
            Text = string.Empty
        };
        var clearButton = CreateButton("清除", new Point(18, 112), ClearRechargeDate);

        Controls.AddRange(
        [
            caption,
            _datePicker,
            _errorLabel,
            clearButton,
            (Button)CancelButton,
            (Button)AcceptButton
        ]);
        ThemeStyler.ApplyDialog(this, theme);
    }

    private static DateTime GetInitialPickerValue(DateOnly? rechargeDate)
    {
        var value = rechargeDate?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        return value < DateTimePicker.MinimumDateTime || value > DateTimePicker.MaximumDateTime
            ? DateTime.Today
            : value;
    }

    private static Button CreateButton(
        string text,
        Point location,
        EventHandler? clickHandler = null)
    {
        var button = new Button
        {
            Location = location,
            Size = new Size(78, 30),
            Text = text,
            UseVisualStyleBackColor = true
        };
        if (clickHandler is not null)
        {
            button.Click += clickHandler;
        }

        return button;
    }

    private void SaveRechargeDate(object? sender, EventArgs eventArgs)
    {
        try
        {
            _service.SetRechargeDate(DateOnly.FromDateTime(_datePicker.Value));
            DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            _errorLabel.Text = "保存失败，请重试";
        }
    }

    private void ClearRechargeDate(object? sender, EventArgs eventArgs)
    {
        try
        {
            _service.ClearRechargeDate();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            _errorLabel.Text = "清除失败，请重试";
        }
    }
}
