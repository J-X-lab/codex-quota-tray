using System.Text;
using System.Text.Json;
using CodexQuota.Domain;

namespace CodexQuota.SystemIntegration;

public sealed class QuotaHistoryService
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding Utf8WithoutBom = new(false);

    private readonly string _filePath;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly List<StoredQuotaSample> _samples = [];
    private DateOnly _lastCleanupDate;

    public QuotaHistoryService(string filePath, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _filePath = Path.GetFullPath(filePath);
        _timeProvider = timeProvider;
        LoadSafely();
    }

    public void Record(string accountKey, QuotaSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountKey);
        ArgumentNullException.ThrowIfNull(snapshot);
        var samples = CreateStoredSamples(accountKey, snapshot);
        if (samples.Count == 0)
        {
            return;
        }

        lock (_gate)
        {
            var addedSample = false;
            foreach (var sample in samples)
            {
                if (IsLatestSampleForWindow(sample))
                {
                    continue;
                }

                _samples.Add(sample);
                AppendSafely(sample);
                addedSample = true;
            }

            if (addedSample)
            {
                CleanupIfNeeded();
            }
        }
    }

    private static IReadOnlyList<StoredQuotaSample> CreateStoredSamples(
        string accountKey,
        QuotaSnapshot snapshot)
    {
        var samples = new List<StoredQuotaSample>(2);
        if (snapshot.WindowDurationMinutes is > 0)
        {
            samples.Add(CreateStoredSample(
                accountKey,
                snapshot.ObservedAt,
                snapshot.UsedPercent,
                snapshot.WindowDurationMinutes.Value));
        }

        var secondary = snapshot.SecondaryWindow;
        if (secondary?.WindowDurationMinutes is > 0 &&
            secondary.WindowDurationMinutes != snapshot.WindowDurationMinutes)
        {
            samples.Add(CreateStoredSample(
                accountKey,
                snapshot.ObservedAt,
                secondary.UsedPercent,
                secondary.WindowDurationMinutes.Value));
        }

        return samples;
    }

    private static StoredQuotaSample CreateStoredSample(
        string accountKey,
        DateTimeOffset observedAt,
        int usedPercent,
        long windowDurationMinutes) =>
        new(
            accountKey,
            observedAt.ToUnixTimeSeconds(),
            Math.Clamp(usedPercent, 0, 100),
            windowDurationMinutes);

    private bool IsLatestSampleForWindow(StoredQuotaSample candidate)
    {
        for (var index = _samples.Count - 1; index >= 0; index--)
        {
            var sample = _samples[index];
            if (sample.AccountKey == candidate.AccountKey &&
                sample.WindowDurationMinutes == candidate.WindowDurationMinutes)
            {
                return sample == candidate;
            }
        }

        return false;
    }

    public IReadOnlyList<QuotaHistorySample> GetSamples(
        string accountKey,
        QuotaHistoryRange range,
        DateTimeOffset now,
        TimeZoneInfo timeZone,
        long windowDurationMinutes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountKey);
        ArgumentNullException.ThrowIfNull(timeZone);
        var (start, end) = GetRange(range, now, timeZone);
        if (end < start)
        {
            return [];
        }

        lock (_gate)
        {
            return _samples
                .Where(sample =>
                    sample.AccountKey == accountKey &&
                    sample.ObservedAtUnixSeconds >= start.ToUnixTimeSeconds() &&
                    sample.ObservedAtUnixSeconds <= end.ToUnixTimeSeconds() &&
                    MatchesWindow(sample.WindowDurationMinutes, windowDurationMinutes))
                .OrderBy(sample => sample.ObservedAtUnixSeconds)
                .Select(sample => new QuotaHistorySample(
                    DateTimeOffset.FromUnixTimeSeconds(sample.ObservedAtUnixSeconds),
                    sample.UsedPercent))
                .ToArray();
        }
    }

    private static bool MatchesWindow(long? storedWindow, long requestedWindow)
    {
        if (requestedWindow == 10080 && storedWindow is null)
        {
            return true;
        }

        return storedWindow == requestedWindow;
    }

    internal static (DateTimeOffset Start, DateTimeOffset End) GetRange(
        QuotaHistoryRange range,
        DateTimeOffset now,
        TimeZoneInfo timeZone)
    {
        if (range == QuotaHistoryRange.Today9To20)
        {
            var localNow = TimeZoneInfo.ConvertTime(now, timeZone);
            var date = DateOnly.FromDateTime(localNow.DateTime);
            var startLocal = date.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Unspecified);
            var endLocal = date.ToDateTime(new TimeOnly(20, 0), DateTimeKind.Unspecified);
            var start = new DateTimeOffset(startLocal, timeZone.GetUtcOffset(startLocal));
            var scheduledEnd = new DateTimeOffset(endLocal, timeZone.GetUtcOffset(endLocal));
            var end = now < scheduledEnd ? now : scheduledEnd;
            return (start, end);
        }

        var duration = range switch
        {
            QuotaHistoryRange.Hour1 => TimeSpan.FromHours(1),
            QuotaHistoryRange.Hours6 => TimeSpan.FromHours(6),
            QuotaHistoryRange.Hours24 => TimeSpan.FromHours(24),
            QuotaHistoryRange.Days7 => TimeSpan.FromDays(7),
            QuotaHistoryRange.Days30 => TimeSpan.FromDays(30),
            _ => throw new ArgumentOutOfRangeException(nameof(range))
        };
        return (now - duration, now);
    }

    private void LoadSafely()
    {
        if (!File.Exists(_filePath))
        {
            _lastCleanupDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            return;
        }

        var cutoff = (_timeProvider.GetUtcNow() - Retention).ToUnixTimeSeconds();
        var needsRewrite = false;
        try
        {
            foreach (var line in File.ReadLines(_filePath, Utf8WithoutBom))
            {
                try
                {
                    var sample = JsonSerializer.Deserialize<StoredQuotaSample>(line, JsonOptions);
                    if (sample is null ||
                        string.IsNullOrWhiteSpace(sample.AccountKey) ||
                        sample.UsedPercent is < 0 or > 100 ||
                        sample.WindowDurationMinutes is <= 0)
                    {
                        needsRewrite = true;
                        continue;
                    }

                    if (sample.ObservedAtUnixSeconds < cutoff)
                    {
                        needsRewrite = true;
                        continue;
                    }

                    _samples.Add(sample);
                }
                catch (JsonException)
                {
                    needsRewrite = true;
                }
            }

            _samples.Sort((left, right) =>
                left.ObservedAtUnixSeconds.CompareTo(right.ObservedAtUnixSeconds));
            if (needsRewrite)
            {
                RewriteSafely();
            }
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException)
        {
            _samples.Clear();
        }

        _lastCleanupDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
    }

    private void AppendSafely(StoredQuotaSample sample)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath)
                ?? throw new InvalidOperationException("Quota history directory is unavailable.");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                _filePath,
                JsonSerializer.Serialize(sample, JsonOptions) + Environment.NewLine,
                Utf8WithoutBom);
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void CleanupIfNeeded()
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (today == _lastCleanupDate)
        {
            return;
        }

        _lastCleanupDate = today;
        var cutoff = (_timeProvider.GetUtcNow() - Retention).ToUnixTimeSeconds();
        _samples.RemoveAll(sample => sample.ObservedAtUnixSeconds < cutoff);
        RewriteSafely();
    }

    private void RewriteSafely()
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath)
                ?? throw new InvalidOperationException("Quota history directory is unavailable.");
            Directory.CreateDirectory(directory);
            var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var lines = _samples.Select(sample => JsonSerializer.Serialize(sample, JsonOptions));
                File.WriteAllLines(temporaryPath, lines, Utf8WithoutBom);
                File.Move(temporaryPath, _filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
        catch (Exception error) when (
            error is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record StoredQuotaSample(
        string AccountKey,
        long ObservedAtUnixSeconds,
        int UsedPercent,
        long? WindowDurationMinutes = null);
}
