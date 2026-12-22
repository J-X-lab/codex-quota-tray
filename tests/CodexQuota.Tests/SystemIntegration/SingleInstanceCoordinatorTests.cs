using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class SingleInstanceCoordinatorTests
{
    [Fact]
    public async Task CoordinatorsWithSameName_CreateOnlyOnePrimary()
    {
        var name = $"CodexQuota.Tests.{Guid.NewGuid():N}";
        await using var primary = new SingleInstanceCoordinator(name);
        await using var secondary = new SingleInstanceCoordinator(name);

        Assert.True(primary.IsPrimary);
        Assert.False(secondary.IsPrimary);
    }

    [Fact]
    public async Task SecondarySignalsPrimaryActivation()
    {
        var name = $"CodexQuota.Tests.{Guid.NewGuid():N}";
        await using var primary = new SingleInstanceCoordinator(name);
        await using var secondary = new SingleInstanceCoordinator(name);
        var activated = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        primary.Activated += (_, _) => activated.TrySetResult(true);

        var signaled = await secondary.SignalPrimaryAsync(
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.True(signaled);
        Assert.True(await activated.Task.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task NewCoordinatorBecomesPrimaryAfterOriginalIsDisposed()
    {
        var name = $"CodexQuota.Tests.{Guid.NewGuid():N}";
        var original = new SingleInstanceCoordinator(name);
        Assert.True(original.IsPrimary);
        await original.DisposeAsync();

        await using var replacement = new SingleInstanceCoordinator(name);
        Assert.True(replacement.IsPrimary);
    }
}
