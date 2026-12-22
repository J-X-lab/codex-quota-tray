using CodexQuota.Codex;
using CodexQuota.Domain;
using CodexQuota.Refresh;
using CodexQuota.SystemIntegration;
using CodexQuota.UI;

namespace CodexQuota;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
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
            var subscriptionDateService = new SubscriptionDateService(
                new RegistrySubscriptionDateStore());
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
                subscriptionDateService,
                backgroundSettingsService,
                appSettingsService,
                client,
                client,
                quotaHistoryService);
            instance.Activated += (_, _) => context.ShowDetails();

            Application.Run(context);
        }
        finally
        {
            instance.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
