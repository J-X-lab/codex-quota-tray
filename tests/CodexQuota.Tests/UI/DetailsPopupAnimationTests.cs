using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodexQuota.Domain;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class DetailsPopupAnimationTests
{
    [Theory]
    [InlineData(-20, 0D, 8, false)]
    [InlineData(0, 0D, 8, false)]
    [InlineData(80, 0.875D, 1, false)]
    [InlineData(160, 1D, 0, true)]
    [InlineData(300, 1D, 0, true)]
    public void GetFrame_UsesClampedEaseOutMotion(
        int elapsedMilliseconds,
        double expectedOpacity,
        int expectedOffsetY,
        bool expectedComplete)
    {
        var frame = DetailsPopupAnimation.GetFrame(
            TimeSpan.FromMilliseconds(elapsedMilliseconds));

        Assert.Equal(expectedOpacity, frame.Opacity, precision: 3);
        Assert.Equal(expectedOffsetY, frame.OffsetY);
        Assert.Equal(expectedComplete, frame.IsComplete);
    }

    [Fact]
    public void ShowAnimatedAt_StartsBelowTargetAndHideRestoresStableState()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var target = new Point(200, 160);

            form.ShowAnimatedAt(target);

            Assert.True(form.Visible);
            Assert.Equal(0D, form.Opacity);
            Assert.Equal(target.X, form.Left);
            Assert.Equal(target.Y + DetailsPopupAnimation.StartOffsetY, form.Top);
            Assert.True(form.IsShowAnimationRunning);

            form.Hide();

            Assert.False(form.Visible);
            Assert.Equal(1D, form.Opacity);
            Assert.Equal(target, form.Location);
            Assert.False(form.IsShowAnimationRunning);
        });
    }

    [Fact]
    public void AdvanceShowAnimation_AtDurationEndsAtTarget()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var target = new Point(200, 160);
            form.ShowAnimatedAt(target);

            form.AdvanceShowAnimation(DetailsPopupAnimation.Duration);

            Assert.Equal(1D, form.Opacity);
            Assert.Equal(target, form.Location);
            Assert.False(form.IsShowAnimationRunning);
        });
    }

    [Fact]
    public void AdvanceShowAnimation_PlusExpansionEndsAtAdjustedBottomAnchoredTarget()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var target = new Point(200, 160);
            var plusSnapshot = new QuotaSnapshot(
                UsedPercent: 12,
                RemainingPercent: 88,
                WindowDurationMinutes: 300,
                ResetsAt: null,
                ObservedAt: DateTimeOffset.Parse("2026-07-13T05:30:00Z"),
                SecondaryWindow: new QuotaWindowSnapshot(34, 66, 10080, null));
            form.ShowAnimatedAt(target);

            form.UpdateView(
                DetailsViewModel.Create(
                    plusSnapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(88));
            form.AdvanceShowAnimation(DetailsPopupAnimation.Duration);

            Assert.Equal(330, form.ClientSize.Height);
            Assert.Equal(new Point(target.X, target.Y - 88), form.Location);
            Assert.False(form.IsShowAnimationRunning);
        });
    }

    [Fact]
    public void ShowAnimatedAt_WhenAlreadyAnimatingDoesNotRestart()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var target = new Point(200, 160);
            form.ShowAnimatedAt(target);
            form.AdvanceShowAnimation(TimeSpan.FromMilliseconds(80));
            var opacity = form.Opacity;
            var location = form.Location;

            form.ShowAnimatedAt(target);

            Assert.Equal(opacity, form.Opacity);
            Assert.Equal(location, form.Location);
            Assert.True(form.IsShowAnimationRunning);
        });
    }

    [Fact]
    public void Hide_WhenShownWithoutAnimationPreservesLocation()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true)
            {
                Location = new Point(200, 160)
            };
            form.Show();

            form.Hide();

            Assert.Equal(new Point(200, 160), form.Location);
            Assert.Equal(1D, form.Opacity);
        });
    }

    [Fact]
    public void Dispose_WhileAnimatingStopsFurtherFrameUpdates()
    {
        RunInSta(() =>
        {
            var form = new DetailsForm(_ => true);
            form.ShowAnimatedAt(new Point(200, 160));

            form.Dispose();
            form.AdvanceShowAnimation(DetailsPopupAnimation.Duration);

            Assert.True(form.IsDisposed);
            Assert.False(form.IsShowAnimationRunning);
        });
    }

    [Fact]
    public void ShowAnimatedAt_TimerCompletesAtTarget()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var target = new Point(200, 160);
            form.ShowAnimatedAt(target);
            var deadline = DateTime.UtcNow.AddSeconds(2);

            while (form.IsShowAnimationRunning && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }

            Assert.True(form.Visible);
            Assert.False(form.IsShowAnimationRunning);
            Assert.Equal(1D, form.Opacity);
            Assert.Equal(target, form.Location);
        });
    }

    [Fact]
    public void ShowAnimatedAt_WhenActivationImmediatelyHidesDoesNotLeaveTimerRunning()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            form.VisibleChanged += (_, _) =>
            {
                if (form.Visible)
                {
                    form.Hide();
                }
            };

            form.ShowAnimatedAt(new Point(200, 160));

            Assert.False(form.Visible);
            Assert.False(form.IsShowAnimationRunning);
            Assert.False(form.IsShowAnimationTimerEnabled);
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
}
