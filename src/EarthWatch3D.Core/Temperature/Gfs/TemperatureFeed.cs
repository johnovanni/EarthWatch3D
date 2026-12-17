using System.Globalization;
using GlobeCore.Feeds;
using GlobeCore.Logging;
using GlobeCore.Time;

namespace EarthWatch3D.Core.Temperature.Gfs;

/// <summary>
/// Keeps NOAA GFS 2 m temperature maps for the hour on the time bar, and a few hours ahead of it while replaying: for each
/// missing hour it reads the file's text index and downloads only the temperature record (about 0.88 MB). Downloads nothing
/// while the layer is not wanted or the daily limit is reached. The scheduler never runs a feed twice at once.
/// </summary>
public sealed class TemperatureFeed : IFeed, IFeedStatusNote
{
    /// <summary>The name of the source's status dot.</summary>
    public const string FeedName = "Temperature";
    /// <summary>
    /// Enough for the whole 7-day replay: the scheduler looks only every 5 s, so a run that ended sooner would stall a replay.
    /// </summary>
    public const int MaxDownloadsPerRun = 200;
    /// <summary>A lower cap for its test: 200 maps take 40 s to decode in a debug build.</summary>
    internal int DownloadCap { get; init; } = MaxDownloadsPerRun;

    private readonly FeedHttp _http;
    private readonly TemperatureStore _store;
    private readonly IClock _clock;
    private readonly Func<bool> _wanted, _paused;
    private readonly Func<DateTime> _displayTime;
    private readonly Func<int> _hoursAhead;
    private readonly IAppLog _log;
    private volatile string? _note;
    private DateTime? _prunedUtc;   // used only by a run, and runs never overlap

    public TemperatureFeed(FeedHttp http, TemperatureStore store, IClock clock, Func<bool> wanted, Func<bool> paused,
        Func<DateTime> displayTime, Func<int> hoursAhead, IAppLog log)
    {
        _http = http; _store = store; _clock = clock; _wanted = wanted; _paused = paused;
        _displayTime = displayTime; _hoursAhead = hoursAhead; _log = log;
    }

    public string Name => FeedName;
    public TimeSpan Interval => TimeSpan.FromMinutes(1);
    /// <summary>How often old maps are looked for, also while the layer is off.</summary>
    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);
    public string? StatusNote => _note;

    /// <summary>Raised on the feed's thread, once per stored map, after it can be read back with <see cref="TemperatureStore.TryGet"/>. The argument is the map's hour.</summary>
    public event EventHandler<DateTime>? MapReady;

    public async Task<FeedRunResult> RunOnceAsync(CancellationToken ct)
    {
        PruneIfDue();   // first: maps saved before the layer was switched off must not stay for good
        if (!_wanted()) return FeedRunResult.Skipped;
        if (_paused()) return FeedRunResult.Paused;

        for (var downloads = 0; ; downloads++)
        {
            ct.ThrowIfCancellationRequested();
            // Read again before every download: the time bar may have moved while the last one was running.
            var now = _clock.UtcNow;
            var latest = GfsFile.NearestHour(now);
            var shown = GfsFile.NearestHour(_displayTime());
            if (shown > latest) shown = latest;
            var ahead = Math.Max(0, _hoursAhead());

            DateTime? missing = null;
            for (var h = shown; h <= latest && h <= shown.AddHours(ahead); h = h.AddHours(1))
                if (!_store.Has(h)) { missing = h; break; }
            if (missing is not { } hour || downloads >= DownloadCap) return FeedRunResult.Ok;

            if (!_wanted()) return FeedRunResult.Skipped;
            if (_paused()) return FeedRunResult.Paused;

            try
            {
                await FetchAsync(hour, now, ct).ConfigureAwait(false);
            }
            // Only the displayed hour decides the result; an hour ahead that fails is logged and fetching ahead stops.
            catch (Exception e) when (hour != shown && e is FormatException or HttpRequestException or TimeoutException or IOException)
            {
                _log.Warn($"{Name}: could not fetch the map for {hour:yyyy-MM-dd HH}:00 UTC ahead of the display: {e.Message}", e);
                return FeedRunResult.Ok;
            }
        }
    }

    private void PruneIfDue()
    {
        var now = _clock.UtcNow;
        if (_prunedUtc is { } last && now >= last && now - last < PruneInterval) return;
        _prunedUtc = now;
        _store.Prune();
    }

    private async Task FetchAsync(DateTime hour, DateTime now, CancellationToken ct)
    {
        _store.EnsureFolder();   // before downloading what could not be kept
        foreach (var file in GfsFile.Candidates(hour, now))
        {
            string index;
            try { index = await _http.GetStringAsync(file.Index, ct).ConfigureAwait(false); }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { continue; }   // not posted yet

            var (from, to) = GfsFile.FindTemperature(index);
            var message = await _http.GetRangeAsync(file.Data, from, to, ct).ConfigureAwait(false);
            _store.Put(hour, message);
            // Not always the map on the globe (it may be for an hour ahead), so the note says what it is.
            _note = string.Create(CultureInfo.InvariantCulture,
                $"Last downloaded: {hour:d MMM HH:mm} UTC, from the {file.RunUtc:HH:mm} UTC run");
            MapReady?.Invoke(this, hour);
            return;
        }
        throw new HttpRequestException($"No NOAA GFS run has posted the map for {hour:yyyy-MM-dd HH}:00 UTC yet.");
    }
}
