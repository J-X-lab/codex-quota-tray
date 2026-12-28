using CodexQuota.Antigravity;
using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is [AntigravityStatusLine.Switch])
        {
            AntigravityStatusLine.Capture(Console.OpenStandardInput(), new RegistryAppSettingsStore(), DateTimeOffset.UtcNow);
            return;
        }

        if (args is [UpdateInstaller.Switch, ..])
        {
            Environment.ExitCode = UpdateInstaller.RunHelper(args);
            return;
        }

        ApplicationConfiguration.Initialize();

        var instance = new SingleInstanceCoordinator();
        try
        {
            if (!instance.IsPrimary)
            {
                instance.SignalPrimaryAsync(
                        TimeSpan.FromSeconds(2),
                        CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
                return;
            }

            var client = new CodexAppServerClient(
                () => new ProcessJsonLineConnection(CodexCommandResolver.Resolve()),
                new QuotaParser(),
                TimeProvider.System);
            var appSettingsService = new AppSettingsService(
                new RegistryAppSettingsStore());
            var coordinator = new RefreshCoordinator(client, new SystemAsyncDelay());
            var scheduler = new RefreshScheduler(
                coordinator,
                new SystemAsyncDelay(),
                appSettingsService.RefreshInterval);
            var executablePath = Environment.ProcessPath ?? Application.ExecutablePath;
            var startupService = new StartupService(
                new RegistryStartupStore(),
                executablePath);
            var settingsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CodexQuota");
            var backgroundSettingsService = new BackgroundSettingsService(
                new RegistryBackgroundSettingsStore(),
                Path.Combine(settingsDirectory, "background.png"));
            var quotaHistoryService = new QuotaHistoryService(
                Path.Combine(settingsDirectory, "quota-history.jsonl"),
                TimeProvider.System);
            var context = new TrayApplicationContext(
                scheduler,
                startupService,
                backgroundSettingsService,
                appSettingsService,
                client,
                client,
                quotaHistoryService,
                new QuotaHistoryService(Path.Combine(settingsDirectory, "gemini-quota-history.jsonl"), TimeProvider.System));
            instance.Activated += (_, _) => context.ShowDetails();
            if (args is [UpdateInstaller.Updated]) context.NotifyUpdated();

            Application.Run(context);
        }
        finally
        {
            instance.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
