using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class SubscriptionDateServiceTests
{
    [Theory]
    [InlineData("2026-07-13", "2026-08-13")]
    [InlineData("2026-01-31", "2026-02-28")]
    [InlineData("2028-01-31", "2028-02-29")]
    public void EstimatedExpiryDate_AddsOneCalendarMonth(
        string recharge,
        string expected)
    {
        var store = new FakeSubscriptionDateStore { Value = recharge };
        var service = new SubscriptionDateService(store);

        Assert.Equal(DateOnly.Parse(expected), service.EstimatedExpiryDate);
    }

    [Fact]
    public void SetRechargeDate_WritesInvariantDateBeforeUpdatingState()
    {
        var store = new FakeSubscriptionDateStore();
        var service = new SubscriptionDateService(store);

        service.SetRechargeDate(new DateOnly(2026, 7, 13));

        Assert.Equal("2026-07-13", store.Value);
        Assert.Equal(new DateOnly(2026, 7, 13), service.RechargeDate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-date")]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    public void Constructor_TreatsMissingOrInvalidValueAsUnset(string? value)
    {
        var service = new SubscriptionDateService(
            new FakeSubscriptionDateStore { Value = value });

        Assert.Null(service.RechargeDate);
        Assert.Null(service.EstimatedExpiryDate);
    }

    [Fact]
    public void Constructor_TreatsReadFailureAsUnset()
    {
        var service = new SubscriptionDateService(
            new FakeSubscriptionDateStore { ReadError = new IOException("read") });

        Assert.Null(service.RechargeDate);
    }

    [Fact]
    public void SetRechargeDate_RetainsOldStateWhenPersistenceFails()
    {
        var store = new FakeSubscriptionDateStore
        {
            Value = "2026-07-13",
            WriteError = new IOException("write")
        };
        var service = new SubscriptionDateService(store);

        Assert.Throws<IOException>(
            () => service.SetRechargeDate(new DateOnly(2026, 8, 1)));

        Assert.Equal(new DateOnly(2026, 7, 13), service.RechargeDate);
    }

    [Fact]
    public void ClearRechargeDate_DeletesValueAndClearsState()
    {
        var store = new FakeSubscriptionDateStore { Value = "2026-07-13" };
        var service = new SubscriptionDateService(store);

        service.ClearRechargeDate();

        Assert.Null(store.Value);
        Assert.Null(service.RechargeDate);
        Assert.Null(service.EstimatedExpiryDate);
    }

    [Fact]
    public void ClearRechargeDate_RetainsOldStateWhenPersistenceFails()
    {
        var store = new FakeSubscriptionDateStore
        {
            Value = "2026-07-13",
            DeleteError = new IOException("delete")
        };
        var service = new SubscriptionDateService(store);

        Assert.Throws<IOException>(() => service.ClearRechargeDate());

        Assert.Equal(new DateOnly(2026, 7, 13), service.RechargeDate);
    }

    private sealed class FakeSubscriptionDateStore : ISubscriptionDateStore
    {
        public string? Value { get; set; }
        public Exception? ReadError { get; init; }
        public Exception? WriteError { get; init; }
        public Exception? DeleteError { get; init; }

        public string? ReadRechargeDate()
        {
            if (ReadError is not null)
            {
                throw ReadError;
            }

            return Value;
        }

        public void WriteRechargeDate(string value)
        {
            if (WriteError is not null)
            {
                throw WriteError;
            }

            Value = value;
        }

        public void DeleteRechargeDate()
        {
            if (DeleteError is not null)
            {
                throw DeleteError;
            }

            Value = null;
        }
    }
}
