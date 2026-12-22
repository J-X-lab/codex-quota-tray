using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

public sealed class BackgroundSettingsFormTests
{
    [Fact]
    public void Constructor_ConfiguresFullRangeOverlaySliderFromSavedValue()
    {
        RunInSta(() =>
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "CodexQuota.Tests",
                Guid.NewGuid().ToString("N"));
            try
            {
                var service = new BackgroundSettingsService(
                    new FakeStore { Value = 63 },
                    Path.Combine(directory, "background.png"));
                using var form = new BackgroundSettingsForm(service);

                var slider = Assert.Single(form.Controls.OfType<TrackBar>());
                Assert.Equal(0, slider.Minimum);
                Assert.Equal(100, slider.Maximum);
                Assert.Equal(63, slider.Value);
                Assert.Contains(
                    form.Controls.OfType<Label>(),
                    label => label.Text == "白色蒙层 63%");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        });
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

    private sealed class FakeStore : IBackgroundSettingsStore
    {
        public int? Value { get; set; }

        public int? ReadOverlayPercent() => Value;

        public void WriteOverlayPercent(int value) => Value = value;
    }
}
