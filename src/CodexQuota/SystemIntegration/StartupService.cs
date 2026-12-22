using Microsoft.Win32;

namespace CodexQuota.SystemIntegration;

public interface IStartupStore
{
    string? ReadRunValue(string name);
    void WriteRunValue(string name, string value);
    void DeleteRunValue(string name);
    bool? ReadStartWithWindowsPreference();
    void WriteStartWithWindowsPreference(bool enabled);
}

public sealed class RegistryStartupStore : IStartupStore
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string PreferencesKeyPath = @"Software\CodexQuota";
    private const string PreferenceName = "StartWithWindows";

    public string? ReadRunValue(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(name) as string;
    }

    public void WriteRunValue(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void DeleteRunValue(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public bool? ReadStartWithWindowsPreference()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PreferencesKeyPath, writable: false);
        var value = key?.GetValue(PreferenceName);
        return value is null ? null : Convert.ToInt32(value) != 0;
    }

    public void WriteStartWithWindowsPreference(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(PreferencesKeyPath, writable: true);
        key.SetValue(PreferenceName, enabled ? 1 : 0, RegistryValueKind.DWord);
    }
}

public sealed class StartupService
{
    private const string RunValueName = "CodexQuota";
    private readonly IStartupStore _store;
    private readonly string _quotedExecutablePath;

    public StartupService(IStartupStore store, string executablePath)
    {
        _store = store;
        _quotedExecutablePath = $"\"{Path.GetFullPath(executablePath)}\"";
    }

    public bool IsEnabled => _store.ReadStartWithWindowsPreference() == true;

    public void Initialize()
    {
        var preference = _store.ReadStartWithWindowsPreference();
        if (preference is null)
        {
            SetEnabled(true);
            return;
        }

        Apply(preference.Value);
    }

    public void SetEnabled(bool enabled)
    {
        _store.WriteStartWithWindowsPreference(enabled);
        Apply(enabled);
    }

    private void Apply(bool enabled)
    {
        if (!enabled)
        {
            _store.DeleteRunValue(RunValueName);
            return;
        }

        if (!string.Equals(
                _store.ReadRunValue(RunValueName),
                _quotedExecutablePath,
                StringComparison.Ordinal))
        {
            _store.WriteRunValue(RunValueName, _quotedExecutablePath);
        }
    }
}
