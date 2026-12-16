using System.Globalization;
using System.Text;
using GlobeCore.Feeds;
using GlobeCore.Logging;
using GlobeCore.Time;

namespace EarthWatch3D.Core.Temperature.Climate;

/// <summary>
/// Keeps NASA GISTEMP's yearly maps: at most once in 24 hours (counted from the last check that got an answer) it asks NASA whether
/// the map file (26 MB) or the table of global means (13 KB) has changed. The table is fetched first, in full, and read; the map
/// with its saved ETag. Only a change of the map file downloads it again; if only the table changed, the saved maps are kept and just the
/// means are updated. A map file that cannot be used (unreadable, or with less in it than the saved record) is remembered by its
/// ETag, which is sent as well from then on, so the same file is never downloaded twice; with no ETag to send, the next
/// download is a day later. While nothing is saved, NASA is asked at every run whether the refused file has been replaced.
/// Downloads nothing while the layer is not wanted or the daily limit is reached, checked before each of the two
/// downloads; once the map has arrived only bad data stops it being kept. Within the 24 hours a wanted run asks nothing and reports
/// again what the last check found. The raw file is never kept. The scheduler never runs a feed twice at once.
/// </summary>
public sealed class ClimateFeed : IFeed, IFeedStatusNote
{
    /// <summary>The name of the source's status dot.</summary>
    public const string FeedName = "Climate";
    public static readonly Uri MapUrl = new("https://data.giss.nasa.gov/pub/gistemp/gistemp1200_GHCNv4_ERSSTv5.nc.gz");
    public static readonly Uri TableUrl = new("https://data.giss.nasa.gov/gistemp/tabledata_v4/GLB.Ts%2BdSST.csv");
    /// <summary>The longest a download of the 26 MB may take: enough for a line of 60 kbit/s.</summary>
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);

    private readonly FeedHttp _http;
    private readonly ClimateStore _store;
    private readonly IClock _clock;
    private readonly Func<bool> _wanted, _paused;
    private readonly IAppLog _log;
    private volatile string? _note;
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

    /// <returns>Attention: NASA's newest file could not be used, and what was saved (if anything) is kept.</returns>
    public async Task<FeedRunResult> RunOnceAsync(CancellationToken ct)
    {
        if (!_wanted()) return FeedRunResult.Skipped;

        var now = _clock.UtcNow;
        var refused = _store.Refused;
        // A time in the future is a clock that was set back: check again rather than wait for it.
        if ((refused?.CheckedUtc ?? _store.CheckedUtc) is { } last && last <= now && now - last < CheckEvery)
        {
            if (refused is null)
            {
                if (_note is null && _store.Load() is { } saved) _note = Note(saved, last);
                // The record in use is up to date, so its dot is not the gray of a source that is not in use. (No note: the saved
                // file was not usable or could not be read, and there is nothing to vouch for.)
                return _note is null ? FeedRunResult.Skipped : FeedRunResult.Ok;
            }
            var kept = _store.Load();
            if (kept is not null || refused is { Readable: false, ETag: null }) return StillRefused(kept, last);
            // Nothing to show, so do not wait a day: asking about the refused file costs only the small table.
        }
        if (_paused()) return FeedRunResult.Paused;

        // Not Load: a file that cannot be read right now is not "nothing saved" (the incomplete-record guard would be skipped).
        var (old, etags) = await Task.Run(_store.LoadWithETags, ct).ConfigureAwait(false);
        // It was refused only for having less than a record that is gone by now.
        if (old is null && refused is { Readable: true }) refused = null;
        _store.EnsureFolder();   // before downloading what could not be kept

        // The small table first, always in full (so its text is at hand if the map changed): a limit that the map's own
        // bytes reach must not stop the record from being kept once the map has arrived, or it would be downloaded again every day.
        ct.ThrowIfCancellationRequested();
        Interlocked.Exchange(ref _downloadedBytes, 0);
        var table = await _http.GetConditionalAsync(TableUrl, null, ct).ConfigureAwait(false);
        var tableChanged = old is null || table.ETag is null || table.ETag != etags.Table;
        string tableText;
        try
        {
            tableText = Text(table);
            Gistemp.CheckTable(tableText);
        }
        catch (FormatException e)
        {
            // Not remembered: it is small, so the next run simply asks again.
            _log.Warn($"{Name}: NASA's table could not be read, so its maps were not asked for. {e.Message}", e);
            return StillRefused(old, now);
        }

        if (!_wanted()) return FeedRunResult.Skipped;
        if (_paused()) return FeedRunResult.Paused;

        ConditionalResponse map;
        Volatile.Write(ref _countingMap, 1);
        // Both files the app knows, in one If-None-Match list: the one the saved record was made from and the refused one.
        var known = string.Join(", ", new[] { old is null ? null : etags.Map, refused?.ETag }.OfType<string>());
        try { map = await _http.GetConditionalAsync(MapUrl, known, ct).ConfigureAwait(false); }
        finally { Volatile.Write(ref _countingMap, 0); }
        // From here on nothing but bad data stops the record from being kept.

        ClimateRecord record;
        if (map.NotModified)
        {
            // The answer names the file NASA has. If it does not, the record is not called current.
            if (refused?.ETag is not null && (old is null || !SameFile(map.ETag, etags.Map)))
            {
                _store.MarkRefused(refused with { CheckedUtc = now });
                return StillRefused(old, now);
            }
            if (!tableChanged) { Checked(old!, now); return FeedRunResult.Ok; }
            var years = await Task.Run(() => Gistemp.WithGlobalMeans(old!.Years, tableText), ct).ConfigureAwait(false);
            // A table with no ETag, or a new ETag over the same numbers, is not a change to announce.
            if (years.Select(y => y.GlobalMeanC).SequenceEqual(old!.Years.Select(y => y.GlobalMeanC))) { Checked(old, now); return FeedRunResult.Ok; }
            record = new ClimateRecord(years, now);
        }
        else
        {
            string? why = null;
            IReadOnlyList<ClimateYear>? years = null;
            try { years = await Task.Run(() => Gistemp.Read(map.Body, tableText), ct).ConfigureAwait(false); }
            catch (FormatException e) { why = e.Message; }
            record = new ClimateRecord(years ?? [], now);
            if (years is not null && old is not null) why = Shortfall(old, record);
            if (why is not null)
            {
                _log.Warn($"{Name}: NASA's new map file was not used. {why}" + (old is null ? "" : " The earlier record is kept."));
                // The refused file sent in spite of its ETag: the ETag is no use, and only the daily wait helps.
                var etag = refused?.ETag is not null && SameFile(map.ETag, refused.ETag) ? null : map.ETag;
                _store.MarkRefused(new RefusedClimateMap(now, etag, Readable: years is not null));
                return StillRefused(old, now);
            }
        }

        _store.Save(record, map.NotModified ? etags.Map : map.ETag, table.ETag);
        _note = Note(record, now);
        RecordReady?.Invoke(this, record);
        return FeedRunResult.Ok;
    }

    private FeedRunResult StillRefused(ClimateRecord? kept, DateTime checkedUtc)
    {
        _note = (kept is null ? "NASA's file couldn't be read" : $"NASA's newer file couldn't be used; keeping the record to {Newest(kept)}") + CheckedOn(checkedUtc);
        return FeedRunResult.Attention;
    }

    /// <summary>The ETags name the same file, whether or not one is marked weak (a server may add or drop the mark).</summary>
    private static bool SameFile(string? a, string? b)
    {
        static string Plain(string etag) => etag.StartsWith("W/", StringComparison.Ordinal) ? etag[2..] : etag;
        return a is not null && b is not null && Plain(a) == Plain(b);
    }

    private void Checked(ClimateRecord record, DateTime now)
    {
        _store.MarkChecked(now);
        _store.ForgetRefused();
        _note = Note(record, now);
    }

    private static string Text(ConditionalResponse table)
    {
        try { return new UTF8Encoding(false, true).GetString(table.Body); }
        catch (DecoderFallbackException e) { throw new FormatException("The table is not text.", e); }
    }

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
        $"NASA GISTEMP to {Newest(r)}" + CheckedOn(checkedUtc);

    private static string CheckedOn(DateTime utc) => ", checked " + utc.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
