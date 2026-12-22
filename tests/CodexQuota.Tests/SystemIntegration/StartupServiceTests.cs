using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class StartupServiceTests
{
    private const string ExecutablePath = @"C:\Apps\Codex Quota\CodexQuota.exe";

    [Fact]
    public void Initialize_EnablesStartupOnFirstLaunch()
    {
        var store = new InMemoryStartupStore();
        var service = new StartupService(store, ExecutablePath);

        service.Initialize();

        Assert.True(service.IsEnabled);
        Assert.True(store.Preference);
        Assert.Equal($"\"{ExecutablePath}\"", store.RunValues["CodexQuota"]);
    }

    [Fact]
    public void Initialize_PreservesExplicitlyDisabledPreference()
    {
        var store = new InMemoryStartupStore { Preference = false };
        store.RunValues["CodexQuota"] = "stale";
        var service = new StartupService(store, ExecutablePath);

        service.Initialize();

        Assert.False(service.IsEnabled);
        Assert.False(store.RunValues.ContainsKey("CodexQuota"));
    }

    [Fact]
    public void SetEnabled_DisablesAndPersistsPreference()
    {
        var store = new InMemoryStartupStore();
        var first = new StartupService(store, ExecutablePath);
        first.Initialize();

        first.SetEnabled(false);
        var nextLaunch = new StartupService(store, ExecutablePath);
        nextLaunch.Initialize();

        Assert.False(nextLaunch.IsEnabled);
        Assert.False(store.Preference);
        Assert.Empty(store.RunValues);
    }

    [Fact]
    public void Initialize_RefreshesRunValueWhenExecutableMoved()
    {
        var store = new InMemoryStartupStore { Preference = true };
        store.RunValues["CodexQuota"] = "\"C:\\Old\\CodexQuota.exe\"";
        var service = new StartupService(store, ExecutablePath);

        service.Initialize();

        Assert.Equal($"\"{ExecutablePath}\"", store.RunValues["CodexQuota"]);
    }

    private sealed class InMemoryStartupStore : IStartupStore
    {
        public Dictionary<string, string> RunValues { get; } =
            new(StringComparer.Ordinal);
        public bool? Preference { get; set; }

        public string? ReadRunValue(string name) =>
            RunValues.GetValueOrDefault(name);

        public void WriteRunValue(string name, string value) =>
            RunValues[name] = value;

        public void DeleteRunValue(string name) => RunValues.Remove(name);

        public bool? ReadStartWithWindowsPreference() => Preference;

        public void WriteStartWithWindowsPreference(bool enabled) =>
            Preference = enabled;
    }
}
