using Microsoft.Win32;

namespace CodexQuota.SystemIntegration;

public sealed class RegistryAppSettingsStore : IAppSettingsStore
{
    private const string PreferencesKeyPath = "Software\\CodexQuota";

    public string? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PreferencesKeyPath, writable: false);
        return key?.GetValue(name)?.ToString();
    }

    public void Write(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(PreferencesKeyPath, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }
}
