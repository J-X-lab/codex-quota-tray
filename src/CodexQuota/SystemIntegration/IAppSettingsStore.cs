namespace CodexQuota.SystemIntegration;

public interface IAppSettingsStore
{
    string? Read(string name);

    void Write(string name, string value);
}
