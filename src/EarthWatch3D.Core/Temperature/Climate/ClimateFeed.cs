using System.Globalization;
using System.Text;
using GlobeCore.Feeds;
using GlobeCore.Logging;
using GlobeCore.Time;

namespace EarthWatch3D.Core.Temperature.Climate;

/// <summary>
/// Keeps NASA GISTEMP's yearly maps: at most once in 24 hours (counted from the last successful check) it asks NASA whether the
/// map file (26 MB) or the table of global means (13 KB) has changed. The table is fetched first, in full; the map with its
/// saved ETag. Only a change of the map file downloads it again; if only the table changed, the saved maps are kept and just the means are updated. Downloads
/// nothing while the layer is not wanted or the daily limit is reached, checked before each of the two downloads; once the map
/// has arrived only bad data stops it being kept. Within the 24 hours a wanted run asks nothing and reports again what the last check found. The raw file is never kept. The scheduler never runs a feed twice at once.
/// </summary>
public sealed class ClimateFeed : IFeed, IFeedStatusNote
{
    /// <summary>The name of the source's status dot.</summary>
    public const string FeedName = "Climate";
    public static readonly Uri MapUrl = new("https://data.giss.nasa.gov/pub/gistemp/gistemp1200_GHCNv4_ERSSTv5.nc.gz");
    public static readonly Uri TableUrl = new("https://data.giss.nasa.gov/gistemp/tabledata_v4/GLB.Ts%2BdSST.csv");
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);

    private readonly FeedHttp _http;
    private readonly ClimateStore _store;
    private readonly IClock _clock;
    private readonly Func<bool> _wanted, _paused;
    private readonly IAppLog _log;
    private volatile string? _note;
    private volatile bool _incomplete;   // the last check found a file that was not good enough to keep
    private long _downloadedBytes;
    private int _countingMap;   // 1 while the map file's request is running

    public ClimateFeed(FeedHttp http, ClimateStore store, IClock clock, Func<bool> wanted, Func<bool> paused, IAppLog log)
    {
        _http = http; _store = store; _clock = clock; _wanted = wanted; _paused = paused; _log = log;
        // The feed lives as long as its client, so there is nothing to unsubscribe.
        http.BytesReceived += n =>
        {
            if (Volatile.Read(ref _countingMap) == 1) Interlocked.Add(ref _downloadedBytes, n);
        };
    }

    public string Name => FeedName;
    public TimeSpan Interval => TimeSpan.FromHours(1);
    public string? StatusNote => _note;

    /// <summary>
    /// The bytes received (as they crossed the network) by the map file's download now running or the last one run; set to 0
    /// when one starts. The size to expect is not available: GlobeCore's client does not report the length NASA announces.
    /// </summary>
    public long DownloadedBytes => Interlocked.Read(ref _downloadedBytes);

    /// <summary>Raised on the feed's thread after a change only (the first download, new maps, or new means), once the record can be read back with <see cref="ClimateStore.Load"/>.</summary>
    public event EventHandler<ClimateRecord>? RecordReady;

    public async Task<FeedRunResult> RunOnceAsync(CancellationToken ct)
    {
        if (!_wanted()) return FeedRunResult.Skipped;
        if (_paused()) return FeedRunResult.Paused;

        var now = _clock.UtcNow;
        // A time in the future is a clock that was set back: check again rather than wait for it.
        if (_store.CheckedUtc is { } last && last <= now && now - last < CheckEvery)
        {
            if (_note is null && _store.Load() is { } saved) _note = Note(saved, last);
            // The record in use is up to date, so its dot is not the gray of a source that is not in use. (No note: the saved
            // file was not usable or could not be read, and there is nothing to vouch for.)
            return _note is null ? FeedRunResult.Skipped : _incomplete ? FeedRunResult.Attention : FeedRunResult.Ok;
        }

        // Not Load: a file that cannot be read right now is not "nothing saved" (the incomplete-record guard would be skipped).
        var (old, etags) = await Task.Run(_store.LoadWithETags, ct).ConfigureAwait(false);
        _store.EnsureFolder();   // before downloading what could not be kept

        // The small table first, always in full (so its text is at hand if the map changed): a limit that the map's own
        // bytes reach must not stop the record from being kept once the map has arrived, or it would be downloaded again every day.
        ct.ThrowIfCancellationRequested();
        Interlocked.Exchange(ref _downloadedBytes, 0);
        var table = await _http.GetConditionalAsync(TableUrl, null, ct).ConfigureAwait(false);
        var tableChanged = old is null || table.ETag is null || table.ETag != etags.Table;

        if (!_wanted()) return FeedRunResult.Skipped;
        if (_paused()) return FeedRunResult.Paused;

        ConditionalResponse map;
        Volatile.Write(ref _countingMap, 1);
        try { map = await _http.GetConditionalAsync(MapUrl, old is null ? null : etags.Map, ct).ConfigureAwait(false); }
        finally { Volatile.Write(ref _countingMap, 0); }
        // From here on nothing but bad data stops the record from being kept.

        if (map.NotModified && old is null) throw new HttpRequestException("NASA says the climate map file is unchanged, but none is saved.");

        ClimateRecord record;
        if (map.NotModified)
        {
            if (!tableChanged) { Checked(old!, now); return FeedRunResult.Ok; }
            var tableText = Text(table);
            var years = await Task.Run(() => Gistemp.WithGlobalMeans(old!.Years, tableText), ct).ConfigureAwait(false);
            // A table with no ETag, or a new ETag over the same numbers, is not a change to announce.
            if (years.Select(y => y.GlobalMeanC).SequenceEqual(old!.Years.Select(y => y.GlobalMeanC))) { Checked(old, now); return FeedRunResult.Ok; }
            record = new ClimateRecord(years, now);
        }
        else
        {
            var tableText = Text(table);
            var years = await Task.Run(() => Gistemp.Read(map.Body, tableText), ct).ConfigureAwait(false);
            record = new ClimateRecord(years, now);
            if (old is not null && Shortfall(old, record) is { } why)
            {
                _log.Warn($"{Name}: {why} The earlier record is kept.");
                _store.MarkChecked(now);   // the next look is in 24 hours, not another 26 MB every hour
                _incomplete = true;
                _note = $"NASA's new file looks incomplete; keeping the record to {Newest(old)}, checked {now.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
                return FeedRunResult.Attention;
            }
        }

        _store.Save(record, map.NotModified ? etags.Map : map.ETag, table.ETag);
        _incomplete = false;
        _note = Note(record, now);
        RecordReady?.Invoke(this, record);
        return FeedRunResult.Ok;
    }

    private void Checked(ClimateRecord record, DateTime now)
    {
        _store.MarkChecked(now);
        _incomplete = false;
        _note = Note(record, now);
    }

    private static string Text(ConditionalResponse table) => new UTF8Encoding(false, true).GetString(table.Body);

    /// <summary>Why the new record must not replace the old one, or null if it may.</summary>
    private static string? Shortfall(ClimateRecord old, ClimateRecord now)
    {
        var (oldComplete, newComplete) = (old.Years.Count(y => !y.IsPartial), now.Years.Count(y => !y.IsPartial));
        if (newComplete < oldComplete) return $"It has {newComplete} complete years, the saved record {oldComplete}.";
        if (Month(now.Years[^1]) < Month(old.Years[^1])) return $"Its newest month is {Newest(now)}, the saved record's {Newest(old)}.";
        return null;
    }

    private static int Month(ClimateYear y) => y.Year * 12 + y.LastMonth;

    private static string Newest(ClimateRecord r) => new DateTime(r.Years[^1].Year, r.Years[^1].LastMonth, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);

    private static string Note(ClimateRecord r, DateTime checkedUtc) =>
        $"NASA GISTEMP to {Newest(r)}, checked {checkedUtc.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
}
