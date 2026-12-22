using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

public sealed class RechargeDateFormTests
{
    [Fact]
    public void SaveButton_PersistsSelectedDateAndReturnsOk()
    {
        RunInSta(() =>
        {
            var store = new FakeSubscriptionDateStore();
            var service = new SubscriptionDateService(store);
            using var form = new RechargeDateForm(service);
            var picker = Assert.Single(form.Controls.OfType<DateTimePicker>());
            picker.Value = new DateTime(2026, 7, 13);
            ShowForInteraction(form);

            FindButton(form, "保存").PerformClick();

            Assert.Equal("2026-07-13", store.Value);
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void ClearButton_DeletesSavedDateAndReturnsOk()
    {
        RunInSta(() =>
        {
            var store = new FakeSubscriptionDateStore { Value = "2026-07-13" };
            var service = new SubscriptionDateService(store);
            using var form = new RechargeDateForm(service);
            ShowForInteraction(form);

            FindButton(form, "清除").PerformClick();

            Assert.Null(store.Value);
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void SaveButton_ShowsInlineErrorAndStaysOpenWhenPersistenceFails()
    {
        RunInSta(() =>
        {
            var service = new SubscriptionDateService(
                new FakeSubscriptionDateStore { WriteError = new IOException("write") });
            using var form = new RechargeDateForm(service);
            ShowForInteraction(form);

            FindButton(form, "保存").PerformClick();

            Assert.Equal(DialogResult.None, form.DialogResult);
            Assert.Contains(
                form.Controls.OfType<Label>(),
                label => label.Text == "保存失败，请重试");
        });
    }

    private static Button FindButton(Form form, string text) =>
        Assert.Single(form.Controls.OfType<Button>(), button => button.Text == text);

    private static void ShowForInteraction(Form form)
    {
        form.Opacity = 0;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-32000, -32000);
        form.Show();
    }

    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception caught)
            {
                error = caught;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "STA UI test timed out.");
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    private sealed class FakeSubscriptionDateStore : ISubscriptionDateStore
    {
        public string? Value { get; set; }
        public Exception? WriteError { get; init; }

        public string? ReadRechargeDate() => Value;

        public void WriteRechargeDate(string value)
        {
            if (WriteError is not null)
            {
                throw WriteError;
            }

            Value = value;
        }

        public void DeleteRechargeDate() => Value = null;
    }
}
