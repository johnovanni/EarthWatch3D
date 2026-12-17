using System.ComponentModel;
using System.Globalization;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Feeds;
using GlobeCore.Logging;

namespace EarthWatch3D.App.Controllers;

/// <summary>
/// Keeps the Temperature layer on the hour nearest the display time: tells the feed which hour to fetch, reads the saved
/// maps off the UI thread, and decides which map is shown and what the card says when there is none. When maps come too
/// late for a fast replay, the globe follows behind with the nearest ones. The last map is removed only when the one for
/// the display time cannot be had (the fetch failed, or the daily download limit is reached). Used on the UI thread,
/// except the members the feed reads.
/// </summary>
public sealed class TemperatureController
{
    public const string LoadingMessage = "Loading temperatures…";
    public const string PausedMessage = "Paused: daily download limit reached";
    /// <summary>While a replay plays, the hours it covers in this time are fetched ahead, but at least <see cref="MinHoursAhead"/>.</summary>
    public static readonly TimeSpan LookAhead = TimeSpan.FromSeconds(10);
    public const int MinHoursAhead = 3;

    private readonly MainViewModel _vm;
    private readonly TemperatureViewModel _temperature;
    private readonly Func<DateTime, TemperatureMap?> _read;
    private readonly Action _runFeedSoon;
    private readonly Func<bool> _limitReached;
    private readonly IAppLog _log;

    // Read by the feed on its own thread.
    private volatile bool _wanted;
    private volatile int _hoursAhead;
    private long _displayTicks, _askedTicks;

    private DateTime? _hour;         // the hour wanted now; null while off
    private bool _missing;           // the store has been read for that hour and has no map
    private bool _failed;            // fetching that hour has failed (the feed keeps trying)
    private bool _paused;            // what the card last said about a missing map: the daily limit
    private DateTime? _askedAgain;   // the hour the feed was sent back for (once), after a run for another hour
    private bool _reading;           // one read of the store is running; never more than one
    private DateTime? _waiting;      // the hour to read when it ends; never more than one

    /// <param name="read">The saved map for an hour, or null (<see cref="TemperatureStore.TryGet"/>). Called on a pool thread.</param>
    /// <param name="runFeedSoon">Makes the Temperature feed due at once.</param>
    /// <param name="limitReached">True while the daily download limit is reached.</param>
    public TemperatureController(MainViewModel vm, Func<DateTime, TemperatureMap?> read, Action runFeedSoon, Func<bool> limitReached, IAppLog log)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _temperature = vm.Temperature;
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _runFeedSoon = runFeedSoon ?? throw new ArgumentNullException(nameof(runFeedSoon));
        _limitReached = limitReached ?? throw new ArgumentNullException(nameof(limitReached));
        _log = log ?? throw new ArgumentNullException(nameof(log));

        _temperature.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TemperatureViewModel.IsOn) or nameof(TemperatureViewModel.View)) Update();
        };
        vm.Timeline.PropertyChanged += OnTimelineChanged;
        vm.DisplayTimeChanged += (_, _) => Update();
        vm.Ticked += (_, _) => CheckLimit();
        Update();
    }

    // ---------------------------------------------------------------- read by the feed, on any thread

    /// <summary>Maps are wanted: the layer is on, in the Now view.</summary>
    public bool Wanted => _wanted;

    public int HoursAhead => _hoursAhead;

    /// <summary>The display time (UTC). The feed asks before each download, so this also notes which hour it works on.</summary>
    public DateTime FeedDisplayTime()
    {
        long ticks = Volatile.Read(ref _displayTicks);
        Volatile.Write(ref _askedTicks, ticks);
        return new DateTime(ticks, DateTimeKind.Utc);
    }

    /// <summary>The hour nearest the last <see cref="FeedDisplayTime"/>: the one the feed's newest result is about.</summary>
    public DateTime HourAskedFor => GfsFile.NearestHour(new DateTime(Volatile.Read(ref _askedTicks), DateTimeKind.Utc));

    // ---------------------------------------------------------------- from the feed, on the UI thread

    /// <summary>The feed has saved the map for an hour.</summary>
    public void OnMapReady(DateTime hour)
    {
        if (IsBetter(hour)) Load(hour);
    }

    /// <summary>The feed's run has ended. <paramref name="askedHour"/> is <see cref="HourAskedFor"/> as it ended.</summary>
    public void OnFeedStatus(FeedStatus status, DateTime askedHour)
    {
        if (_hour is not { } hour)
        {
            // Switched off while this run was going on: one more, which is skipped, turns the dot gray.
            if (status.State != FeedState.Idle) _runFeedSoon();
            return;
        }
        if (_temperature.Map?.ValidUtc == hour) return;   // nothing is missing
        switch (status.State)
        {
            // The scheduler ignores RunSoon while the feed runs, so a run that ended without looking at this hour is followed
            // by another at once. Idle: the layer was off for a moment. Otherwise the time moved on meanwhile; then only once
            // for each hour, because a feed that fails before it reads the time must keep its growing wait between tries.
            case FeedState.Idle:
                _runFeedSoon();
                break;
            case FeedState.Ok or FeedState.Retrying or FeedState.Failing when askedHour != hour && _askedAgain != hour:
                _askedAgain = hour;
                _runFeedSoon();
                break;
            case FeedState.Ok:
                Load(hour);   // the map is saved, yet it was not read (the file was busy, say)
                break;
            case FeedState.Retrying or FeedState.Failing or FeedState.Paused:
                _failed = true;   // if the limit is what stopped it, the card says that instead
                if (!_missing) break;   // still being read: that result decides
                ShowMissing(hour);
                break;
        }
    }

    /// <summary>Reads whose result has not been taken in yet, at most one running and one waiting (the tests wait for them).</summary>
    internal int PendingReads => (_reading ? 1 : 0) + (_waiting is null ? 0 : 1);

    // ---------------------------------------------------------------- the display

    private void OnTimelineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TimelineViewModel.IsPlaying) or nameof(TimelineViewModel.Speed)) Update();
    }

    private void Update()
    {
        // Before the feed is told to run, so it reads the new values.
        Volatile.Write(ref _displayTicks, _vm.DisplayTimeUtc.Ticks);
        int aheadBefore = _hoursAhead;
        _hoursAhead = _vm.Timeline.IsPlaying
            ? Math.Max(MinHoursAhead, (int)Math.Ceiling(LookAhead.TotalHours * _vm.Timeline.Speed))
            : 0;
        _wanted = _temperature.IsOn && _temperature.View == TemperatureView.Now;

        DateTime? hour = _wanted ? GfsFile.NearestHour(_vm.DisplayTimeUtc) : null;
        if (hour == _hour)
        {
            if (hour is not null && _hoursAhead > aheadBefore) _runFeedSoon();   // Play, or a higher speed
            return;
        }
        _hour = hour;
        _missing = _failed = _paused = false;
        _askedAgain = null;
        if (hour is not { } wanted)
        {
            _temperature.Map = null;
            _temperature.IsLoading = false;
            _temperature.Message = null;
            _runFeedSoon();   // the run is skipped, which turns the dot gray
            return;
        }
        _runFeedSoon();   // also when this hour is here already: the hours ahead may not be
        if (_temperature.Map?.ValidUtc == wanted)
        {
            _temperature.IsLoading = false;
            _temperature.Message = null;
            return;
        }
        _temperature.IsLoading = true;
        // With a map on the globe the card says so only once this hour proves not to be saved: reading it takes 10 ms.
        if (_temperature.Map is null) _temperature.Message = _limitReached() ? PausedMessage : LoadingMessage;
        Load(wanted);
    }

    /// <summary>
    /// Whether the map for <paramref name="hour"/> should replace what is on the globe: it is the hour wanted, or, while that
    /// one is still on its way, nearer to it than the map shown (or there is none). Once the card has said that the hour
    /// wanted cannot be had, no other hour takes its place.
    /// </summary>
    private bool IsBetter(DateTime hour)
    {
        if (_hour is not { } wanted) return false;
        var shown = _temperature.Map?.ValidUtc;
        if (hour == wanted) return shown != wanted;
        if (_failed || _paused || _limitReached()) return false;
        return shown is not { } s || (hour - wanted).Duration() < (s - wanted).Duration();
    }

    /// <summary>
    /// Reads the map for an hour, or lets it wait for the read that is running. Only the newest hour asked for waits, so a
    /// fast drag does not decode every hour it passes; but a map that has just arrived never takes the place of the hour wanted.
    /// </summary>
    private void Load(DateTime hour)
    {
        if (!_reading) _ = ReadInTurnAsync(hour);
        else if (hour == _hour || _waiting is null || _waiting != _hour) _waiting = hour;
    }

    // Never throws: nothing awaits it.
    private async Task ReadInTurnAsync(DateTime first)
    {
        _reading = true;
        try
        {
            for (DateTime? hour = first; hour is { } h; (hour, _waiting) = (_waiting, null))
                if (IsBetter(h)) await ReadAndShowAsync(h);   // it may have become pointless while it waited
        }
        finally { _reading = false; }
    }

    private async Task ReadAndShowAsync(DateTime hour)
    {
        TemperatureMap? map = null;
        try { map = await Task.Run(() => _read(hour)); }
        catch (Exception ex) { _log.Error($"The temperature map for {hour:yyyy-MM-dd HH}:00 UTC could not be read", ex); }

        if (!IsBetter(hour)) return;   // the time moved on, a later read was quicker, or the layer is off
        if (map is not null)
        {
            _temperature.Map = map;
            if (_hour != hour) return;   // behind the clock: the card names this map's hour and still says "Loading"
            _missing = _failed = _paused = false;
            _temperature.IsLoading = false;
            _temperature.Message = null;
        }
        else if (_hour == hour && _waiting != hour)   // if it waits, its map has arrived meanwhile: that read decides
        {
            _missing = true;
            ShowMissing(hour);
        }
    }

    // The card for an hour with no saved map. Only while it is still on its way does another hour's map stay.
    private void ShowMissing(DateTime hour)
    {
        _paused = _limitReached();
        bool coming = !_paused && !_failed;
        if (!coming) _temperature.Map = null;
        _temperature.IsLoading = coming;
        _temperature.Message = _paused ? PausedMessage
            : _failed ? string.Create(CultureInfo.InvariantCulture, $"No temperature map for {hour:HH:mm} UTC. Still trying.")
            : LoadingMessage;
    }

    // Once a second: the limit can be reached by any source, and lifted at midnight or in Settings.
    private void CheckLimit()
    {
        if (_hour is not { } hour || !_missing || _limitReached() == _paused) return;
        if (_paused)
        {
            _failed = false;
            _runFeedSoon();
        }
        ShowMissing(hour);
    }
}
