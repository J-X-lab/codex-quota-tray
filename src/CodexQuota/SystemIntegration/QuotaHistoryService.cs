using CodexQuota.Domain;

namespace CodexQuota.SystemIntegration;

public sealed class QuotaHistoryService
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private readonly TimeProvider _timeProvider;
    private readonly QuotaHistoryJournal _journal;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<(QuotaHistoryIndex.Slice Slice, int Budget), QuotaHistoryTrend> _views = [];
    private QuotaHistoryIndex _index = new();
    private DateOnly _lastCleanupDate;
    private bool _loaded;

    public QuotaHistoryService(string filePath, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _journal = new QuotaHistoryJournal(Path.GetFullPath(filePath));
    }

    public void Record(string accountKey, QuotaSnapshot snapshot)
    {
        _gate.Wait();
        try
        {
            RecordCore(accountKey, snapshot);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task RecordAsync(
        string accountKey, QuotaSnapshot snapshot, CancellationToken cancellationToken = default) =>
        RunAsync(() =>
        {
            RecordCore(accountKey, snapshot);
            return true;
        }, cancellationToken);

    public IReadOnlyList<QuotaHistorySample> GetSamples(
        string accountKey,
        QuotaHistoryRange range,
        DateTimeOffset now,
        TimeZoneInfo timeZone,
        long windowDurationMinutes)
    {
        _gate.Wait();
        try
        {
            var slice = Find(accountKey, range, now, timeZone, windowDurationMinutes);
            return QuotaHistoryTrends.CopyRange(slice.Series, slice.Start, slice.Count);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<QuotaHistoryTrend> GetTrendAsync(
        string accountKey,
        QuotaHistoryRange range,
        DateTimeOffset now,
        TimeZoneInfo timeZone,
        long windowDurationMinutes,
        int maxPoints = 640,
        CancellationToken cancellationToken = default,
        long? pinnedUtcTicks = null) =>
        RunAsync(() =>
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 2);
            var slice = Find(accountKey, range, now, timeZone, windowDurationMinutes);
            cancellationToken.ThrowIfCancellationRequested();
            if (pinnedUtcTicks.HasValue && slice.Count > maxPoints)
                return QuotaHistoryTrends.FromRange(slice.Series, slice.Start, slice.Count, maxPoints, pinnedUtcTicks);
            if (_views.TryGetValue((slice, maxPoints), out var cached))
            {
                return cached;
            }
            var trend = QuotaHistoryTrends.FromRange(slice.Series, slice.Start, slice.Count, maxPoints);
            // Six ranges for two windows. Never retain unbounded caller-selected point budgets.
            if (_views.Count >= 12)
            {
                _views.Clear();
            }
            if (maxPoints <= 2048)
            {
                _views[(slice, maxPoints)] = trend;
            }
            return trend;
        }, cancellationToken);

    // Queue before scheduling work: a subsequent range request must see earlier records.
    // Cancellation may skip a queued write, but never interrupt an in-progress append.
    private async Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(work, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private QuotaHistoryIndex.Slice Find(
        string key, QuotaHistoryRange range, DateTimeOffset now, TimeZoneInfo zone, long duration)
    {
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(zone);
        var (start, end) = GetRange(range, now, zone);
        EnsureLoaded();
        return _index.Find(new(key, duration), start.ToUnixTimeSeconds(), end.ToUnixTimeSeconds());
    }

    private void EnsureLoaded()
    {
        if (_journal.ReloadRequested)
        {
            InvalidateIndex();
        }
        if (_loaded)
        {
            return;
        }

        _lastCleanupDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (_journal.TryLoad(_timeProvider.GetUtcNow() - Retention, out var loaded))
        {
            var recovered = false;
            foreach (var pending in _index.Entries())
            {
                recovered |= loaded.Upsert(pending);
            }
            _index = loaded;
            _views.Clear();
            _loaded = true;
            if (recovered)
            {
                _journal.Save([], _index, true);
            }
        }
    }

    private void RecordCore(string accountKey, QuotaSnapshot snapshot)
    {
        ValidateKey(accountKey);
        ArgumentNullException.ThrowIfNull(snapshot);
        var primary = snapshot.WindowDurationMinutes;
        var secondary = snapshot.SecondaryWindow;
        if (primary is not > 0 && secondary?.WindowDurationMinutes is not > 0)
        {
            return;
        }

        if (_loaded && _journal.HasChanged())
        {
            // An externally restored or deleted file is authoritative. Do not
            // merge the old in-memory history back over the user's replacement.
            InvalidateIndex();
        }
        EnsureLoaded();
        var at = snapshot.ObservedAt.ToUnixTimeSeconds();
        var cutoff = (_timeProvider.GetUtcNow() - Retention).ToUnixTimeSeconds();
        if (at < cutoff)
        {
            return;
        }

        var updates = new List<QuotaHistoryEntry>(2);
        if (primary is > 0)
        {
            Add(primary.Value, snapshot.UsedPercent, snapshot.ResetsAt);
        }
        if (secondary?.WindowDurationMinutes is > 0 && secondary.WindowDurationMinutes != primary)
        {
            Add(secondary.WindowDurationMinutes.Value, secondary.UsedPercent, secondary.ResetsAt);
        }
        Persist(updates, cutoff);

        void Add(long duration, int used, DateTimeOffset? reset)
        {
            var entry = new QuotaHistoryEntry(accountKey, at, Math.Clamp(used, 0, 100),
                duration, reset?.ToUnixTimeSeconds());
            if (_index.Upsert(entry))
            {
                updates.Add(entry);
            }
        }
    }

    private void InvalidateIndex()
    {
        _index = new QuotaHistoryIndex();
        _views.Clear();
        _loaded = false;
    }

    private void Persist(List<QuotaHistoryEntry> updates, long cutoff)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var expired = _lastCleanupDate != today && _index.RemoveBefore(cutoff);
        _lastCleanupDate = today;
        if (updates.Count > 0 || expired)
        {
            _views.Clear();
        }
        if (_loaded && (updates.Count > 0 || expired || _journal.PendingRewrite))
        {
            _journal.Save(updates, _index, expired);
        }
    }

    private static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, QuotaHistoryEntry.MaxKeyLength);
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
}
