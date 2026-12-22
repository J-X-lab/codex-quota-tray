using CodexQuota.Domain;

namespace CodexQuota.Tests.Domain;

public sealed class QuotaVisualStateTests
{
    [Theory]
    [InlineData(null, "--", QuotaColorKind.Unavailable)]
    [InlineData(100, "100", QuotaColorKind.Green)]
    [InlineData(21, "21", QuotaColorKind.Green)]
    [InlineData(20, "20", QuotaColorKind.Orange)]
    [InlineData(6, "6", QuotaColorKind.Orange)]
    [InlineData(5, "5", QuotaColorKind.Red)]
    [InlineData(0, "0", QuotaColorKind.Red)]
    public void FromRemaining_ReturnsExpectedTextAndColor(
        int? remaining,
        string expectedText,
        QuotaColorKind expectedColor)
    {
        var state = QuotaVisualState.FromRemaining(remaining);

        Assert.Equal(expectedText, state.Text);
        Assert.Equal(expectedColor, state.ColorKind);
    }

    [Theory]
    [InlineData(-1, "0", QuotaColorKind.Red)]
    [InlineData(101, "100", QuotaColorKind.Green)]
    public void FromRemaining_ClampsTextOutsidePercentageRange(
        int remaining,
        string expectedText,
        QuotaColorKind expectedColor)
    {
        var state = QuotaVisualState.FromRemaining(remaining);

        Assert.Equal(expectedText, state.Text);
        Assert.Equal(expectedColor, state.ColorKind);
    }
}
