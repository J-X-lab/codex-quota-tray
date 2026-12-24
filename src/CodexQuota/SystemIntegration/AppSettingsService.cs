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

    public AppThemeMode ThemeMode { get; private set; }

    public bool ShowUsageHistory { get; private set; }
    public bool ClassicLayout { get; private set; }
    public bool DynamicCover { get; private set; }
    public QuotaStyle QuotaStyle { get; private set; }

    public UsageHistoryRange UsageRange { get; private set; }

    public bool ShowQuotaHistory { get; private set; }

    public QuotaHistoryRange QuotaRange { get; private set; }

    public QuotaHistoryWindowMode QuotaWindowMode { get; private set; }

    public AppSettingsService(IAppSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        RefreshInterval = ReadRefreshInterval();
        ThemeMode = ParseEnum(ReadSafely("ThemeMode"), AppThemeMode.FollowSystem);
        ShowUsageHistory = ReadBoolean("ShowUsageHistory", defaultValue: true);
        ClassicLayout = ReadBoolean("ClassicLayout", defaultValue: false);
        DynamicCover = ReadBoolean("DynamicCover", defaultValue: false);
        QuotaStyle = ParseEnum(ReadSafely("QuotaStyle"), QuotaStyle.AnimatedRing);
        UsageRange = ParseEnum(ReadSafely("UsageRange"), UsageHistoryRange.Days30);
        ShowQuotaHistory = ReadBoolean("ShowQuotaHistory", defaultValue: true);
        var range = ReadSafely("QuotaRange");
        QuotaRange = string.Equals(range, "Today9To20", StringComparison.OrdinalIgnoreCase)
            ? QuotaHistoryRange.Today : ParseEnum(range, QuotaHistoryRange.Hours24);
        QuotaWindowMode = ParseEnum(ReadSafely("QuotaWindowMode"), QuotaHistoryWindowMode.FiveHour);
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

    public void SetThemeMode(AppThemeMode value)
    {
        WriteEnum("ThemeMode", value);
        ThemeMode = value;
    }

    public void SetShowUsageHistory(bool value)
    {
        WriteBoolean("ShowUsageHistory", value);
        ShowUsageHistory = value;
    }

    public void SetClassicLayout(bool value)
    {
        WriteBoolean("ClassicLayout", value);
        ClassicLayout = value;
    }

    public void SetDynamicCover(bool value)
    {
        WriteBoolean("DynamicCover", value);
        DynamicCover = value;
    }

    public void SetQuotaStyle(QuotaStyle value)
    {
        WriteEnum("QuotaStyle", value);
        QuotaStyle = value;
    }

    public void SetUsageRange(UsageHistoryRange value)
    {
        WriteEnum("UsageRange", value);
        UsageRange = value;
    }

    public void SetShowQuotaHistory(bool value)
    {
        WriteBoolean("ShowQuotaHistory", value);
        ShowQuotaHistory = value;
    }

    public void SetQuotaRange(QuotaHistoryRange value)
    {
        WriteEnum("QuotaRange", value);
        QuotaRange = value;
    }

    public void SetQuotaWindowMode(QuotaHistoryWindowMode value)
    {
        WriteEnum("QuotaWindowMode", value);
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
