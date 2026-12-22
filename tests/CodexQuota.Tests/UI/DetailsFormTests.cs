using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodexQuota.Domain;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota.Tests.UI;

[Collection("Desktop")]
public sealed class DetailsFormTests
{
    private static readonly QuotaSnapshot Snapshot = new(
        UsedPercent: 10,
        RemainingPercent: 90,
        WindowDurationMinutes: 10080,
        ResetsAt: DateTimeOffset.Parse("2026-07-20T01:05:00Z"),
        ObservedAt: DateTimeOffset.Parse("2026-07-13T05:30:00Z"));

    [Fact]
    public void ClassicKeyboardRefreshUsesTheSameEnabledStateAsTheButton()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var count = 0;
            form.RefreshRequested += (_, _) => count++;
            var key = typeof(DetailsForm).GetMethod("ProcessCmdKey",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            bool Press(Keys keys) => (bool)key.Invoke(form, [new Message(), keys])!;
            Assert.True(Press(Keys.F5));
            Assert.True(Press(Keys.Control | Keys.R));
            Assert.Equal(2, count);
            form.SetRefreshing(true);
            Assert.True(Press(Keys.F5));
            Assert.Equal(2, count);
        });
    }

    [Fact]
    public void RepeatedHoverAtSameClassicPointDoesNotReformatTooltip()
    {
        RunInSta(() =>
        {
            using var chart = new HistoryChartControl { Size = new(200, 90) };
            var calls = 0;
            chart.SetData("Title", "", [new(Snapshot.ObservedAt, 35), new(Snapshot.ObservedAt.AddHours(1), 50)],
                Color.Blue, true, x => { calls++; return x.ToString(); }, t => t.ToString("t"));
            var move = typeof(HistoryChartControl).GetMethod("OnMouseMove",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            foreach (var x in new[] { 10, 11, 15, 187, 181 })
                move.Invoke(chart, [new MouseEventArgs(MouseButtons.None, 0, x, 40, 0)]);
            Assert.Equal(2, calls);
        });
    }

    [Fact]
    public void ClassicDailySeriesUsesLatestCalendarDateEvenWhenImportedOutOfOrder()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm();
            var end = new DateOnly(2026, 12, 21);
            var report = new AccountUsageHistory([new(end, 77), new(end.AddDays(-3), 10)], new(87, 77, 1, 1, 1));
            form.UpdateHistoryCharts(report, UsageHistoryRange.Days7, [], QuotaHistoryRange.Hours24, TimeZoneInfo.Utc);
            var series = form.Controls.OfType<HistoryChartControl>().Single(x => x.ChartTitle == "Token 日用量");
            Assert.Equal(77, series.Points[^1].Value);
            Assert.Equal(10, series.Points[^4].Value);
        });
    }

    [Fact]
    public void UpdateView_RemovesSubscriptionRowAndKeepsResetVisible()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm();
            var viewModel = DetailsViewModel.Create(
                Snapshot,
                ManualRefreshStatus.None,
                TimeZoneInfo.Utc);

            form.UpdateView(viewModel, QuotaVisualState.FromRemaining(90));

            Assert.DoesNotContain(Descendants(form).OfType<Label>(), label => label.Text == "预计到期");
            Assert.Contains(form.Controls.OfType<Label>(), label => label.Text == "2026-07-20 01:05");
            Assert.Equal(242, form.ClientSize.Height);
            var footer = Assert.Single(
                form.Controls.OfType<Label>(),
                label => label.Text.StartsWith("最后更新"));
            Assert.Equal(214, footer.Top);
        });
    }

    [Fact]
    public void UpdateView_PreservesCompactFooterAfterSync()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm();
            form.UpdateView(
                DetailsViewModel.Create(
                    null,
                    ManualRefreshStatus.Refreshing,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(null));
            Assert.Equal(242, form.ClientSize.Height);

            form.UpdateView(
                DetailsViewModel.Create(
                    Snapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));

            Assert.Equal(242, form.ClientSize.Height);
            var footer = Assert.Single(
                form.Controls.OfType<Label>(),
                label => label.Text.StartsWith("最后更新"));
            Assert.Equal(214, footer.Top);
        });
    }

    [Fact]
    public void UpdateView_PlusShowsWeeklySummaryAndProRestoresSingleWindowLayout()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var plusSnapshot = Snapshot with
            {
                UsedPercent = 12,
                RemainingPercent = 88,
                WindowDurationMinutes = 300,
                SecondaryWindow = new QuotaWindowSnapshot(
                    UsedPercent: 34,
                    RemainingPercent: 66,
                    WindowDurationMinutes: 10080,
                    ResetsAt: DateTimeOffset.Parse("2026-07-27T02:15:00Z"))
            };

            form.UpdateView(
                DetailsViewModel.Create(
                    plusSnapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(88));
            form.Show();

            var summary = Assert.Single(
                form.Controls.OfType<QuotaWindowSummaryControl>());
            Assert.True(summary.Visible);
            Assert.Equal("周额度", summary.WindowName);
            Assert.Equal("66%", summary.RemainingText);
            Assert.Equal("34%", summary.UsedText);
            Assert.Equal("2026-07-27 02:15", summary.ResetValueText);
            Assert.Equal(66, summary.ProgressValue);
            Assert.Equal(330, form.ClientSize.Height);

            form.UpdateView(
                DetailsViewModel.Create(
                    Snapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(96));

            Assert.False(summary.Visible);
            Assert.Equal(242, form.ClientSize.Height);
        });
    }

    [Fact]
    public void UpdateView_PlusStacksWeeklySummaryImmediatelyBeforeCharts()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            form.ConfigureCharts(showUsageHistory: true, showQuotaHistory: true);
            var plusSnapshot = Snapshot with
            {
                WindowDurationMinutes = 300,
                SecondaryWindow = new QuotaWindowSnapshot(
                    UsedPercent: 34,
                    RemainingPercent: 66,
                    WindowDurationMinutes: 10080,
                    ResetsAt: null)
            };

            form.UpdateView(
                DetailsViewModel.Create(
                    plusSnapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));

            var summary = Assert.Single(
                form.Controls.OfType<QuotaWindowSummaryControl>());
            var charts = form.Controls
                .OfType<HistoryChartControl>()
                .OrderBy(control => control.Top)
                .ToArray();
            var footer = Assert.Single(
                form.Controls.OfType<Label>(),
                label => label.Text.StartsWith("最后更新"));

            Assert.Equal(214, summary.Top);
            Assert.Equal([302, 390], charts.Select(chart => chart.Top));
            Assert.Equal(478, footer.Top);
            Assert.Equal(506, form.ClientSize.Height);
        });
    }

    [Fact]
    public void UpdateView_VisibleFormKeepsBottomEdgeWhenQuotaLayoutChanges()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true)
            {
                Location = new Point(100, 200)
            };
            form.UpdateView(
                DetailsViewModel.Create(
                    Snapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));
            form.Show();
            var anchoredBottom = form.Bottom;
            var plusSnapshot = Snapshot with
            {
                WindowDurationMinutes = 300,
                SecondaryWindow = new QuotaWindowSnapshot(34, 66, 10080, null)
            };

            form.UpdateView(
                DetailsViewModel.Create(
                    plusSnapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));

            Assert.Equal(anchoredBottom, form.Bottom);
            Assert.Equal(330, form.ClientSize.Height);

            form.UpdateView(
                DetailsViewModel.Create(
                    Snapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));

            Assert.Equal(anchoredBottom, form.Bottom);
            Assert.Equal(242, form.ClientSize.Height);
        });
    }

    [Fact]
    public void DetailsForm_ShowsRightAlignedVectorRefreshButtonThatRaisesRefreshRequest()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var footer = Assert.Single(
                form.Controls.OfType<Label>(),
                label => label.Text == "等待首次同步");
            var refreshButton = Assert.Single(
                form.Controls.OfType<DetailsForm.RefreshButton>());
            var refreshRequests = 0;
            form.RefreshRequested += (_, _) => refreshRequests++;

            Assert.Equal(string.Empty, refreshButton.Text);
            Assert.Equal(footer.ForeColor, refreshButton.ForeColor);
            Assert.Equal(294, refreshButton.Right);
            Assert.Equal(footer.Top, refreshButton.Top);

            form.Show();
            refreshButton.PerformClick();
            Assert.Equal(1, refreshRequests);

            form.SetRefreshEnabled(false);
            refreshButton.PerformClick();
            Assert.Equal(1, refreshRequests);
        });
    }

    [Fact]
    public void UpdateView_MovesRefreshGlyphWithChartVisibility()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var refreshButton = Assert.Single(
                form.Controls.OfType<DetailsForm.RefreshButton>());

            form.ConfigureCharts(showUsageHistory: true, showQuotaHistory: false);
            Assert.Equal(302, refreshButton.Top);

            form.ConfigureCharts(showUsageHistory: false, showQuotaHistory: false);

            form.UpdateView(
                DetailsViewModel.Create(
                    Snapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));

            Assert.Equal(214, refreshButton.Top);
        });
    }

    [Fact]
    public void ConfigureCharts_StacksTwoFullWidthPanelsBeforeFooter()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);

            form.ConfigureCharts(showUsageHistory: true, showQuotaHistory: true);

            var charts = form.Controls
                .OfType<HistoryChartControl>()
                .OrderBy(control => control.Top)
                .ToArray();
            Assert.Equal(2, charts.Length);
            Assert.All(charts, chart => Assert.Equal(new Size(276, 80), chart.Size));
            Assert.Equal([214, 302], charts.Select(chart => chart.Top));
            var footer = Assert.Single(
                form.Controls.OfType<Label>(),
                label => label.Text == "等待首次同步");
            Assert.Equal(390, footer.Top);
            Assert.Equal(418, form.ClientSize.Height);
        });
    }

    [Fact]
    public void UpdateView_KeepsChartsBetweenResetAndFooter()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            form.ConfigureCharts(showUsageHistory: true, showQuotaHistory: true);

            form.UpdateView(
                DetailsViewModel.Create(
                    Snapshot,
                    ManualRefreshStatus.None,
                    TimeZoneInfo.Utc),
                QuotaVisualState.FromRemaining(90));

            var charts = form.Controls
                .OfType<HistoryChartControl>()
                .OrderBy(control => control.Top)
                .ToArray();
            Assert.Equal([214, 302], charts.Select(chart => chart.Top));
            var footer = Assert.Single(
                form.Controls.OfType<Label>(),
                label => label.Text.StartsWith("最后更新"));
            Assert.Equal(390, footer.Top);
            Assert.Equal(418, form.ClientSize.Height);
        });
    }

    [Fact]
    public void UpdateHistoryCharts_UsesUsageBucketsAndQuotaSamples()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var usage = new AccountUsageHistory(
                [
                    new DailyTokenUsage(new DateOnly(2026, 7, 10), 100),
                    new DailyTokenUsage(new DateOnly(2026, 7, 13), 200)
                ],
                new AccountUsageSummary(null, null, null, null, null));
            var quota = new[]
            {
                new QuotaHistorySample(
                    DateTimeOffset.Parse("2026-07-13T04:00:00Z"),
                    10),
                new QuotaHistorySample(
                    DateTimeOffset.Parse("2026-07-13T05:00:00Z"),
                    20)
            };

            form.UpdateHistoryCharts(
                usage,
                UsageHistoryRange.Days7,
                quota,
                QuotaHistoryRange.Today9To20,
                TimeZoneInfo.Utc,
                "5 小时额度");

            var charts = form.Controls.OfType<HistoryChartControl>().ToArray();
            var usageChart = Assert.Single(charts, chart => chart.ChartTitle == "Token 日用量");
            var quotaChart = Assert.Single(charts, chart => chart.ChartTitle == "5 小时额度使用");
            Assert.Equal(7, usageChart.Points.Count);
            Assert.Equal(
                [0D, 0D, 0D, 100D, 0D, 0D, 200D],
                usageChart.Points.Select(point => point.Value));
            Assert.Equal(
                new DateOnly(2026, 7, 13),
                DateOnly.FromDateTime(usageChart.Points[^1].Timestamp.UtcDateTime));
            Assert.Equal(2, quotaChart.Points.Count);
            Assert.False(usageChart.ShowsLatestValue);
            Assert.True(quotaChart.ShowsLatestValue);
            Assert.Null(usageChart.SummaryText);
            Assert.Equal("10%", quotaChart.SummaryText);
        });
    }

    [Fact]
    public void UpdateHistoryCharts_ReplacesTitleAndSamplesWhenWindowChanges()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var fiveHourSamples = new[]
            {
                new QuotaHistorySample(
                    DateTimeOffset.Parse("2026-07-13T04:00:00Z"),
                    20),
                new QuotaHistorySample(
                    DateTimeOffset.Parse("2026-07-13T05:00:00Z"),
                    25)
            };
            var weeklySamples = new[]
            {
                new QuotaHistorySample(
                    DateTimeOffset.Parse("2026-07-13T04:00:00Z"),
                    40),
                new QuotaHistorySample(
                    DateTimeOffset.Parse("2026-07-13T05:00:00Z"),
                    45)
            };

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days7,
                fiveHourSamples,
                QuotaHistoryRange.Hours24,
                TimeZoneInfo.Utc,
                "5 小时额度");
            var quotaChart = Assert.Single(
                form.Controls.OfType<HistoryChartControl>(),
                chart => chart.ChartTitle == "5 小时额度使用");
            Assert.Equal([20D, 25D], quotaChart.Points.Select(point => point.Value));

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days7,
                weeklySamples,
                QuotaHistoryRange.Hours24,
                TimeZoneInfo.Utc,
                "周额度");

            Assert.Equal("周额度使用", quotaChart.ChartTitle);
            Assert.Equal([40D, 45D], quotaChart.Points.Select(point => point.Value));
        });
    }

    [Fact]
    public void UpdateHistoryCharts_AccumulatesRangeUsageAcrossQuotaReset()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var quota = new[]
            {
                new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T01:00:00Z"), 90),
                new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T02:00:00Z"), 98),
                new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T03:00:00Z"), 3),
                new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T04:00:00Z"), 8)
            };

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days7,
                quota,
                QuotaHistoryRange.Hours24,
                TimeZoneInfo.Utc);

            var quotaChart = Assert.Single(
                form.Controls.OfType<HistoryChartControl>(),
                chart => chart.ChartTitle == "额度使用");
            Assert.Equal("16%", quotaChart.SummaryText);
        });
    }

    [Fact]
    public void UpdateHistoryCharts_SingleQuotaSampleShowsZeroRangeUsage()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days7,
                [new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T04:00:00Z"), 42)],
                QuotaHistoryRange.Hour1,
                TimeZoneInfo.Utc);

            var quotaChart = Assert.Single(
                form.Controls.OfType<HistoryChartControl>(),
                chart => chart.ChartTitle == "额度使用");
            Assert.Equal("0%", quotaChart.SummaryText);
        });
    }

    [Fact]
    public void UpdateHistoryCharts_EmptyQuotaRangeHasNoSummary()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days7,
                Array.Empty<QuotaHistorySample>(),
                QuotaHistoryRange.Hour1,
                TimeZoneInfo.Utc);

            var quotaChart = Assert.Single(
                form.Controls.OfType<HistoryChartControl>(),
                chart => chart.ChartTitle == "额度使用");
            Assert.Null(quotaChart.SummaryText);
        });
    }

    [Fact]
    public void UpdateHistoryCharts_NormalizesQuotaSampleOrderAndDuplicateTimestamps()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var duplicateTime = DateTimeOffset.Parse("2026-07-13T02:00:00Z");
            var quota = new[]
            {
                new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T03:00:00Z"), 30),
                new QuotaHistorySample(duplicateTime, 25),
                new QuotaHistorySample(DateTimeOffset.Parse("2026-07-13T01:00:00Z"), 10),
                new QuotaHistorySample(duplicateTime, 20)
            };

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days7,
                quota,
                QuotaHistoryRange.Hours24,
                TimeZoneInfo.Utc);

            var quotaChart = Assert.Single(
                form.Controls.OfType<HistoryChartControl>(),
                chart => chart.ChartTitle == "额度使用");
            Assert.Equal("20%", quotaChart.SummaryText);
        });
    }

    [Fact]
    public void UpdateHistoryCharts_AllowsRangeUsageAboveOneHundredPercent()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var start = DateTimeOffset.Parse("2026-07-01T00:00:00Z");
            var usedValues = new[] { 10, 100, 5, 100, 5, 50 };
            var quota = usedValues
                .Select((used, index) => new QuotaHistorySample(start.AddDays(index), used))
                .ToArray();

            form.UpdateHistoryCharts(
                usageHistory: null,
                UsageHistoryRange.Days30,
                quota,
                QuotaHistoryRange.Days30,
                TimeZoneInfo.Utc);

            var quotaChart = Assert.Single(
                form.Controls.OfType<HistoryChartControl>(),
                chart => chart.ChartTitle == "额度使用");
            Assert.Equal("240%", quotaChart.SummaryText);
        });
    }

    [Fact]
    public void ApplyTheme_UsesDarkCardAndRefreshAnimationState()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var refreshButton = Assert.Single(
                form.Controls.OfType<DetailsForm.RefreshButton>());

            form.ApplyTheme(ResolvedTheme.Dark);
            form.SetRefreshing(true);

            Assert.True(form.BackColor.GetBrightness() < 0.2F);
            Assert.True(refreshButton.ForeColor.GetBrightness() > 0.45F);
            Assert.False(refreshButton.Enabled);

            form.SetRefreshing(false);
            Assert.True(refreshButton.Enabled);
        });
    }

    [Fact]
    public void SetRefreshing_RotatesRenderedRefreshGlyph()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var refreshButton = Assert.Single(
                form.Controls.OfType<DetailsForm.RefreshButton>());
            form.Show();
            form.SetRefreshing(true);
            using var first = new Bitmap(refreshButton.Width, refreshButton.Height);
            refreshButton.DrawToBitmap(first, refreshButton.ClientRectangle);

            Thread.Sleep(100);
            Application.DoEvents();
            using var second = new Bitmap(refreshButton.Width, refreshButton.Height);
            refreshButton.DrawToBitmap(second, refreshButton.ClientRectangle);

            Assert.NotEqual(GetPixelSignature(first), GetPixelSignature(second));
        });
    }

    [Theory]
    [InlineData(96, 16f)]
    [InlineData(144, 24f)]
    [InlineData(192, 32f)]
    public void DetailsCardChrome_ScalesLogicalRadiusWithDpi(int dpi, float expected)
    {
        Assert.Equal(expected, DetailsCardChrome.GetRadius(dpi));
    }

    [Fact]
    public void DetailsCardChrome_DrawBorder_ReachesAllFourEdgeMidpoints()
    {
        using var bitmap = new Bitmap(312, 242);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);

        DetailsCardChrome.DrawBorder(graphics, bitmap.Size, dpi: 96);

        AssertBorderPixel(bitmap.GetPixel(bitmap.Width / 2, 0));
        AssertBorderPixel(bitmap.GetPixel(bitmap.Width / 2, bitmap.Height - 1));
        AssertBorderPixel(bitmap.GetPixel(0, bitmap.Height / 2));
        AssertBorderPixel(bitmap.GetPixel(bitmap.Width - 1, bitmap.Height / 2));
    }

    [Fact]
    public void HandleCreation_DwmSuccess_UsesNativeRoundedCorners()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);

            _ = form.Handle;

            Assert.Null(form.Region);
            Assert.Equal(new Size(312, 242), form.ClientSize);
        });
    }

    [Fact]
    public void HandleCreation_DwmFailure_KeepsFallbackRegionWithoutChangingSize()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => false);

            _ = form.Handle;

            Assert.NotNull(form.Region);
            Assert.Equal(new Size(312, 242), form.ClientSize);
        });
    }

    [Fact]
    public void DetailsCardBackground_Draw_AppliesConfiguredWhiteOverlay()
    {
        using var background = new Bitmap(10, 10);
        using (var backgroundGraphics = Graphics.FromImage(background))
        {
            backgroundGraphics.Clear(Color.Black);
        }

        using var rendered = new Bitmap(20, 20);
        using (var graphics = Graphics.FromImage(rendered))
        {
            DetailsCardBackground.Draw(
                graphics,
                new Rectangle(Point.Empty, rendered.Size),
                background,
                overlayPercent: 78);
        }

        var pixel = rendered.GetPixel(10, 10);
        Assert.InRange(pixel.R, 198, 200);
        Assert.InRange(pixel.G, 198, 200);
        Assert.InRange(pixel.B, 198, 200);
    }

    [Fact]
    public void DetailsForm_UsesReadableSecondaryTextAndCapsuleProgress()
    {
        RunInSta(() =>
        {
            using var form = new DetailsForm(_ => true);
            var controls = Descendants(form).ToArray();
            var secondaryLabels = controls
                .OfType<Label>()
                .Where(label => label.Text is "已使用" or "额度窗口" or "下次重置"
                    or "等待首次同步")
                .ToArray();

            Assert.Equal(4, secondaryLabels.Length);
            Assert.All(
                secondaryLabels,
                label =>
                {
                    Assert.True(label.ForeColor.GetBrightness() < 0.55F);
                    Assert.True(label.Font.Size >= 8F);
                });

            var progress = Assert.Single(form.Controls.OfType<QuotaProgressBar>());
            Assert.Equal(138, progress.Width);
            Assert.Equal(10, progress.Height);
            progress.Value = 101;
            Assert.Equal(100, progress.Value);
            progress.Value = -1;
            Assert.Equal(0, progress.Value);
        });
    }

    [Fact]
    public void RoundedStatCard_DrawSurface_PreservesBackgroundVisibility()
    {
        using var bitmap = new Bitmap(133, 50);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Black);

        RoundedStatCard.DrawSurface(
            graphics,
            new RectangleF(0.5F, 0.5F, 132F, 49F));

        var center = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        Assert.InRange(center.R, 110, 125);
        Assert.InRange(center.G, 110, 125);
        Assert.InRange(center.B, 110, 125);
    }

    private static void AssertBorderPixel(Color pixel)
    {
        Assert.InRange(pixel.R, 225, 250);
        Assert.InRange(pixel.G, 227, 251);
        Assert.InRange(pixel.B, 231, 253);
    }

    private static int GetPixelSignature(Bitmap bitmap)
    {
        var hash = new HashCode();
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                hash.Add(bitmap.GetPixel(x, y).ToArgb());
            }
        }

        return hash.ToHashCode();
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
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
