using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;

namespace CodexQuota.SystemIntegration;

public sealed class AppSettingsService
{
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromMinutes(1.0);

    public static readonly TimeSpan[] SupportedRefreshIntervals = new TimeSpan[4]
    {
        TimeSpan.FromSeconds(30.0),
        TimeSpan.FromMinutes(1.0),
        TimeSpan.FromMinutes(5.0),
        TimeSpan.FromMinutes(10.0)
    };

    private readonly IAppSettingsStore _store;

    public TimeSpan RefreshInterval { get; private set; }
    public QuotaProvider Provider { get; private set; }

    public AppThemeMode ThemeMode { get; private set; }
    internal PanelTheme PanelTheme { get; private set; }
    internal bool ScenePaused { get; private set; }

    public bool ShowUsageHistory { get; private set; }
    internal bool ShowGeminiCredits { get; private set; }
    public bool ClassicLayout { get; private set; }
    public CoverScene Scene { get; private set; }
    public bool DynamicCover => Scene != CoverScene.Default;
    public QuotaStyle QuotaStyle { get; private set; }
    public bool ShowTextShadow { get; private set; }
    public bool UseCustomCover { get; private set; }

    public UsageHistoryRange UsageRange { get; private set; }

    public bool ShowQuotaHistory { get; private set; }

    public QuotaHistoryRange QuotaRange { get; private set; }

    public QuotaHistoryWindowMode QuotaWindowMode { get; private set; }

    public AppSettingsService(IAppSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        RefreshInterval = ReadRefreshInterval();
        Provider = ParseEnum(ReadSafely("QuotaProvider"), QuotaProvider.Codex);
        ThemeMode = ParseEnum(ReadSafely("ThemeMode"), AppThemeMode.FollowSystem);
        PanelTheme = ParseEnum(ReadSafely("PanelTheme"), PanelTheme.Original);
        ScenePaused = ReadBoolean("ScenePaused", defaultValue: false);
        ReadChartSettings();
        ShowGeminiCredits = ReadBoolean("ShowGeminiCredits", defaultValue: false);
        ClassicLayout = ReadBoolean("ClassicLayout", defaultValue: false);
        // Preview 14 and earlier only had an on/off setting for the valley.
        Scene = ReadSafely("CoverScene") is { } scene
            ? ParseEnum(scene, CoverScene.Default)
            : ReadBoolean("DynamicCover", defaultValue: false) ? CoverScene.Valley : CoverScene.Default;
        QuotaStyle = ParseEnum(ReadSafely("QuotaStyle"), QuotaStyle.AnimatedRing);
        ShowTextShadow = ReadBoolean("ShowTextShadow", defaultValue: true);
        // Existing installations prefer their saved picture until a built-in scene is explicitly selected.
        UseCustomCover = ReadBoolean("UseCustomCover", defaultValue: true);
    }

    private string ChartSetting(string name) => Provider == QuotaProvider.Gemini ? "Gemini" + name : name;

    private void ReadChartSettings()
    {
        ShowUsageHistory = ReadBoolean(ChartSetting("ShowUsageHistory"), defaultValue: true);
        UsageRange = ParseEnum(ReadSafely(ChartSetting("UsageRange")), UsageHistoryRange.Days30);
        ShowQuotaHistory = ReadBoolean(ChartSetting("ShowQuotaHistory"), defaultValue: true);
        var range = ReadSafely(ChartSetting("QuotaRange"));
        QuotaRange = string.Equals(range, "Today9To20", StringComparison.OrdinalIgnoreCase)
            ? QuotaHistoryRange.Today : ParseEnum(range, QuotaHistoryRange.Hours24);
        QuotaWindowMode = ParseEnum(ReadSafely(ChartSetting("QuotaWindowMode")), QuotaHistoryWindowMode.FiveHour);
    }

    public void SetRefreshInterval(TimeSpan value)
    {
        if (!SupportedRefreshIntervals.Contains(value))
        {
            throw new ArgumentOutOfRangeException("value");
        }
        Write("RefreshInterval", ((int)value.TotalSeconds).ToString(CultureInfo.InvariantCulture));
        RefreshInterval = value;
    }

    public void SetProvider(QuotaProvider value)
    {
        WriteEnum("QuotaProvider", value);
        Provider = value;
        ReadChartSettings();
    }

    public void SetThemeMode(AppThemeMode value)
    {
        WriteEnum("ThemeMode", value);
        ThemeMode = value;
    }

    internal void SetPanelTheme(PanelTheme value)
    {
        WriteEnum("PanelTheme", value);
        PanelTheme = value;
    }

    internal void SetScenePaused(bool value)
    {
        WriteBoolean("ScenePaused", value);
        ScenePaused = value;
    }

    internal void SetShowGeminiCredits(bool value)
    {
        WriteBoolean("ShowGeminiCredits", value);
        ShowGeminiCredits = value;
    }

    public void SetShowUsageHistory(bool value)
    {
        WriteBoolean(ChartSetting("ShowUsageHistory"), value);
        ShowUsageHistory = value;
    }

    public void SetClassicLayout(bool value)
    {
        WriteBoolean("ClassicLayout", value);
        ClassicLayout = value;
    }

    public void SetDynamicCover(bool value) => SetScene(value ? CoverScene.Valley : CoverScene.Default);

    public void SetScene(CoverScene scene)
    {
        WriteEnum("CoverScene", scene);
        Scene = scene;
    }

    public void SetQuotaStyle(QuotaStyle value)
    {
        WriteEnum("QuotaStyle", value);
        QuotaStyle = value;
    }

    public void SetShowTextShadow(bool value)
    {
        WriteBoolean("ShowTextShadow", value);
        ShowTextShadow = value;
    }

    internal void SaveCover(CoverScene scene, bool showTextShadow, bool useCustomCover, Action saveImage)
    {
        var previous = (Scene, ShowTextShadow, UseCustomCover);
        try
        {
            Apply(scene, showTextShadow, useCustomCover);
            saveImage();
        }
        catch
        {
            Apply(previous.Scene, previous.ShowTextShadow, previous.UseCustomCover);
            throw;
        }

        void Apply(CoverScene next, bool shadow, bool custom)
        {
            if (next != Scene) SetScene(next);
            if (shadow != ShowTextShadow) SetShowTextShadow(shadow);
            if (custom == UseCustomCover) return;
            WriteBoolean("UseCustomCover", custom);
            UseCustomCover = custom;
        }
    }

    public void SetUsageRange(UsageHistoryRange value)
    {
        WriteEnum(ChartSetting("UsageRange"), value);
        UsageRange = value;
    }

    public void SetShowQuotaHistory(bool value)
    {
        WriteBoolean(ChartSetting("ShowQuotaHistory"), value);
        ShowQuotaHistory = value;
    }

    public void SetQuotaRange(QuotaHistoryRange value)
    {
        WriteEnum(ChartSetting("QuotaRange"), value);
        QuotaRange = value;
    }

    public void SetQuotaWindowMode(QuotaHistoryWindowMode value)
    {
        WriteEnum(ChartSetting("QuotaWindowMode"), value);
        QuotaWindowMode = value;
    }

    private TimeSpan ReadRefreshInterval()
    {
        if (!int.TryParse(ReadSafely("RefreshInterval"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
        {
            return DefaultRefreshInterval;
        }
        TimeSpan timeSpan = TimeSpan.FromSeconds(result);
        if (!SupportedRefreshIntervals.Contains(timeSpan))
        {
            return DefaultRefreshInterval;
        }
        return timeSpan;
    }

    private static T ParseEnum<T>(string? value, T defaultValue) where T : struct, Enum
    {
        if (!Enum.TryParse<T>(value, ignoreCase: true, out var result) || !Enum.IsDefined(result))
        {
            return defaultValue;
        }
        return result;
    }

    private bool ReadBoolean(string name, bool defaultValue)
    {
        if (!bool.TryParse(ReadSafely(name), out var result))
        {
            return defaultValue;
        }
        return result;
    }

    private string? ReadSafely(string name)
    {
        try
        {
            return _store.Read(name);
        }
        catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException) ? 1 : 0) != 0)
        {
            return null;
        }
    }

    private void WriteEnum<T>(string name, T value) where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException("value");
        }
        Write(name, value.ToString());
    }

    private void WriteBoolean(string name, bool value)
    {
        Write(name, value.ToString());
    }

    private void Write(string name, string value)
    {
        _store.Write(name, value);
    }
}
