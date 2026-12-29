using CodexQuota.SystemIntegration;

namespace CodexQuota.Tests.SystemIntegration;

public sealed class AppSettingsServiceTests
{
    [Fact]
    public void PanelDesignAndPlaybackPersistWithoutReplacingPreviousAppearanceOrProviderSettings()
    {
        var store = new FakeStore();
        var settings = new AppSettingsService(store);
        Assert.Equal(PanelTheme.Original, settings.PanelTheme);
        Assert.False(settings.ScenePaused);
        settings.SetThemeMode(AppThemeMode.Dark);
        settings.SetQuotaStyle(QuotaStyle.WaterLevel);
        settings.SetScene(CoverScene.Valley);
        settings.SetScenePaused(true);
        foreach (var theme in Enum.GetValues<PanelTheme>())
        {
            settings.SetPanelTheme(theme);
            settings = new AppSettingsService(store);
            settings.SetProvider(QuotaProvider.Gemini);
            Assert.Equal(theme, settings.PanelTheme);
            Assert.True(settings.ScenePaused);
            Assert.Equal(AppThemeMode.Dark, settings.ThemeMode);
            Assert.Equal(QuotaStyle.WaterLevel, settings.QuotaStyle);
            Assert.Equal(CoverScene.Valley, settings.Scene);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.SetPanelTheme((PanelTheme)99));
        store.Values["PanelTheme"] = "unknown";
        Assert.Equal(PanelTheme.Original, new AppSettingsService(store).PanelTheme);
    }

    [Fact]
    public void DashboardIsDefaultAndClassicLayoutSurvivesRestart()
    {
        var store = new FakeStore();
        var settings = new AppSettingsService(store);
        Assert.False(settings.ClassicLayout);
        settings.SetClassicLayout(true);
        Assert.True(new AppSettingsService(store).ClassicLayout);
        settings.SetClassicLayout(false);
        Assert.False(new AppSettingsService(store).ClassicLayout);
    }

    [Fact]
    public void LegacyValleyAndExistingPhotoArePreservedUntilAnExplicitSave()
    {
        var store = new FakeStore { Values = { ["DynamicCover"] = "True" } };
        var settings = new AppSettingsService(store);
        Assert.Equal(CoverScene.Valley, settings.Scene);
        Assert.True(settings.UseCustomCover);
        Assert.True(settings.ShowTextShadow);
        Assert.Single(store.Values);
    }

    [Fact]
    public void FailedImageSaveRollsBackTheNewSceneAndShadowTogether()
    {
        var store = new FakeStore();
        var settings = new AppSettingsService(store);
        Assert.Throws<IOException>(() => settings.SaveCover(CoverScene.PaperTide, false, false,
            () => throw new IOException("Cannot save image")));
        foreach (var current in new[] { settings, new AppSettingsService(store) })
        {
            Assert.Equal(CoverScene.Default, current.Scene);
            Assert.True(current.UseCustomCover);
            Assert.True(current.ShowTextShadow);
        }
    }

    [Fact]
    public void Constructor_UsesRecommendedDefaults()
    {
        var service = new AppSettingsService(new FakeStore());

        Assert.Equal(QuotaProvider.Codex, service.Provider);
        Assert.Equal(TimeSpan.FromMinutes(1), service.RefreshInterval);
        Assert.Equal(AppThemeMode.FollowSystem, service.ThemeMode);
        Assert.Equal(QuotaStyle.AnimatedRing, service.QuotaStyle);
        Assert.True(service.ShowTextShadow);
        Assert.True(service.ShowUsageHistory);
        Assert.Equal(UsageHistoryRange.Days30, service.UsageRange);
        Assert.True(service.ShowQuotaHistory);
        Assert.Equal(QuotaHistoryRange.Hours24, service.QuotaRange);
        Assert.Equal(QuotaHistoryWindowMode.FiveHour, service.QuotaWindowMode);
    }

    [Fact]
    public void Settings_PersistAndReload()
    {
        var store = new FakeStore();
        var service = new AppSettingsService(store);

        service.SetRefreshInterval(TimeSpan.FromSeconds(30));
        service.SetProvider(QuotaProvider.Gemini);
        service.SetThemeMode(AppThemeMode.Dark);
        service.SetQuotaStyle(QuotaStyle.WaterLevel);
        service.SetShowTextShadow(false);
        service.SetShowUsageHistory(false);
        service.SetUsageRange(UsageHistoryRange.Days90);
        service.SetShowQuotaHistory(false);
        service.SetQuotaRange(QuotaHistoryRange.Today);
        service.SetQuotaWindowMode(QuotaHistoryWindowMode.Weekly);
        var reloaded = new AppSettingsService(store);

        Assert.Equal(TimeSpan.FromSeconds(30), reloaded.RefreshInterval);
        Assert.Equal(QuotaProvider.Gemini, reloaded.Provider);
        Assert.Equal(AppThemeMode.Dark, reloaded.ThemeMode);
        Assert.Equal(QuotaStyle.WaterLevel, reloaded.QuotaStyle);
        Assert.False(reloaded.ShowTextShadow);
        Assert.False(reloaded.ShowUsageHistory);
        Assert.Equal(UsageHistoryRange.Days90, reloaded.UsageRange);
        Assert.False(reloaded.ShowQuotaHistory);
        Assert.Equal(QuotaHistoryRange.Today, reloaded.QuotaRange);
        Assert.Equal(QuotaHistoryWindowMode.Weekly, reloaded.QuotaWindowMode);
    }

    [Fact]
    public void GeminiChartPreferencesAreIndependentOfTheOriginalCodexKeys()
    {
        var store = new FakeStore();
        var settings = new AppSettingsService(store);
        settings.SetShowUsageHistory(false);
        settings.SetQuotaRange(QuotaHistoryRange.Today);
        settings.SetProvider(QuotaProvider.Gemini);
        Assert.True(settings.ShowUsageHistory);
        Assert.Equal(QuotaHistoryRange.Hours24, settings.QuotaRange);
        settings.SetUsageRange(UsageHistoryRange.Days7);
        settings.SetQuotaWindowMode(QuotaHistoryWindowMode.Weekly);
        settings.SetShowQuotaHistory(false);
        settings.SetProvider(QuotaProvider.Codex);
        Assert.True(settings.ShowQuotaHistory);
        Assert.False(settings.ShowUsageHistory);
        Assert.Equal(QuotaHistoryRange.Today, settings.QuotaRange);
        Assert.Equal(UsageHistoryRange.Days30, settings.UsageRange);
        Assert.Equal(QuotaHistoryWindowMode.FiveHour, settings.QuotaWindowMode);
        var restarted = new AppSettingsService(store);
        restarted.SetProvider(QuotaProvider.Gemini);
        Assert.False(restarted.ShowQuotaHistory);
        Assert.True(restarted.ShowUsageHistory);
        Assert.Equal(UsageHistoryRange.Days7, restarted.UsageRange);
        Assert.Equal(QuotaHistoryWindowMode.Weekly, restarted.QuotaWindowMode);
    }

    [Fact]
    public void Constructor_ReadsPreviousWorkHoursAsTodayWithoutRewritingSettings()
    {
        var store = new FakeStore { Values = { ["QuotaRange"] = "Today9To20" } };
        var settings = new AppSettingsService(store);
        Assert.Equal(QuotaHistoryRange.Today, settings.QuotaRange);
        Assert.Equal("Today9To20", store.Values["QuotaRange"]);
    }

    [Fact]
    public void Constructor_IgnoresUnsupportedStoredValues()
    {
        var store = new FakeStore
        {
            Values =
            {
                ["RefreshInterval"] = "13",
                ["QuotaProvider"] = "Unknown",
                ["ThemeMode"] = "Unknown",
                ["QuotaStyle"] = "99",
                ["ShowTextShadow"] = "unknown",
                ["ShowUsageHistory"] = "maybe",
                ["UsageRange"] = "Days365",
                ["QuotaRange"] = "Yesterday",
                ["QuotaWindowMode"] = "Monthly"
            }
        };

        var service = new AppSettingsService(store);

        Assert.Equal(AppSettingsService.DefaultRefreshInterval, service.RefreshInterval);
        Assert.Equal(QuotaProvider.Codex, service.Provider);
        Assert.Equal(AppThemeMode.FollowSystem, service.ThemeMode);
        Assert.Equal(QuotaStyle.AnimatedRing, service.QuotaStyle);
        Assert.True(service.ShowTextShadow);
        Assert.True(service.ShowUsageHistory);
        Assert.Equal(UsageHistoryRange.Days30, service.UsageRange);
        Assert.Equal(QuotaHistoryRange.Hours24, service.QuotaRange);
        Assert.Equal(QuotaHistoryWindowMode.FiveHour, service.QuotaWindowMode);
    }

    private sealed class FakeStore : IAppSettingsStore
    {
        public Dictionary<string, string> Values { get; } = [];

        public string? Read(string name) => Values.GetValueOrDefault(name);

        public void Write(string name, string value) => Values[name] = value;
    }
}
