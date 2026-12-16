using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core.Temperature.Climate;
using GlobeCore.Feeds;
using GlobeCore.Logging;

namespace EarthWatch3D.App.Controllers;

/// <summary>
/// Keeps the Climate view supplied: reads the saved record off the UI thread the first time the view is opened, has the feed
/// look for a newer one each time (the feed asks NASA at most once a day), says what is happening while there is nothing to
/// show, and moves Play on. A record once shown is never taken away. Used on the UI thread, except <see cref="Wanted"/>.
/// </summary>
public sealed class ClimateController
{
    public const string FailedMessage = "Couldn't download NASA's record. Still trying.";
    /// <summary>NASA's file was downloaded but not understood. The feed does not download the same file again, so there is nothing to try.</summary>
    public const string RefusedMessage = "NASA's file couldn't be read. The app will look for another.";
    public const string UnreadableMessage = "Couldn't open the saved record. Trying again.";
    /// <summary>The size of NASA's map file. The client does not report the length NASA announces, so it is "about" this.</summary>
    public const int DownloadMb = 26;
    /// <summary>A saved file that could not be opened is tried again at every so many ticks (seconds).</summary>
    private const int TicksBetweenReads = 5;
    private static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(500), PlayEvery = TimeSpan.FromMilliseconds(50);

    private readonly TemperatureViewModel _temperature;
    private readonly Func<ClimateRecord?> _read;
    private readonly Action _runFeedSoon;
    private readonly Func<bool> _limitReached;
    private readonly Func<long> _downloadedBytes;
    private readonly IAppLog _log;
    private readonly TimeZoneInfo _zone;
    private readonly DispatcherTimer _poll = new() { Interval = PollEvery };
    private readonly DispatcherTimer _play = new(DispatcherPriority.Normal) { Interval = PlayEvery };
    private readonly Stopwatch _sinceAdvance = new();

    private volatile bool _wanted;   // read by the feed on its own thread
    private bool _unreadable;        // the last read found a file it could not open
    private int _ticksSinceRead;     // since then
    private bool _failed;            // the feed's last run failed, and the next has not received anything yet
    private bool _refused;           // the feed's last answer: NASA's newest file could not be used
    private bool _putOff;            // the last check was due, but the daily limit was reached
    private long? _bytesOfLastRun;   // what the feed's count stood at when its last run ended; null once a new run has changed it

    /// <param name="read">The saved record, or null if there is none. Throws if the file cannot be opened now. Called on a pool thread.</param>
    /// <param name="runFeedSoon">Makes the Climate feed due at once; does nothing while it runs.</param>
    /// <param name="limitReached">True while the daily download limit is reached.</param>
    /// <param name="downloadedBytes"><see cref="ClimateFeed.DownloadedBytes"/>.</param>
    /// <param name="zone">The time zone of the dates on the card; null for this computer's.</param>
    public ClimateController(MainViewModel vm, Func<ClimateRecord?> read, Action runFeedSoon, Func<bool> limitReached, Func<long> downloadedBytes, IAppLog log,
        TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(vm);
        _temperature = vm.Temperature;
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _runFeedSoon = runFeedSoon ?? throw new ArgumentNullException(nameof(runFeedSoon));
        _limitReached = limitReached ?? throw new ArgumentNullException(nameof(limitReached));
        _downloadedBytes = downloadedBytes ?? throw new ArgumentNullException(nameof(downloadedBytes));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _zone = zone ?? TimeZoneInfo.Local;

        _poll.Tick += (_, _) => Poll();
        _play.Tick += (_, _) => Play();
        _temperature.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TemperatureViewModel.IsClimate)) Update();
            else if (e.PropertyName == nameof(TemperatureViewModel.IsPlayingYears)) StartOrStopPlay();
        };
        _temperature.TryAgainRequested += (_, _) => TryAgain();
        vm.Ticked += (_, _) => OnTicked();
        Update();
    }

    /// <summary>
    /// The year to show when the first record arrives (<c>--climate-year</c>): the nearest year the record has, said in the log
    /// if it is not that year. Asked for once; the user's own choices are kept after it.
    /// </summary>
    public int? StartYear { get; set; }

    /// <summary>The Climate view is open. Safe to read from any thread.</summary>
    public bool Wanted => _wanted;

    /// <summary>The saved record is being read (the tests wait for it).</summary>
    internal bool IsReading { get; private set; }

    // ---------------------------------------------------------------- from the feed, on the UI thread

    /// <summary>The feed has saved a record. Kept also when the view has been left meanwhile.</summary>
    public void OnRecordReady(ClimateRecord record)
    {
        ShowRecord(record);
        Refresh();
    }

    /// <summary>The feed's run has ended.</summary>
    public void OnFeedStatus(FeedStatus status)
    {
        _bytesOfLastRun = _downloadedBytes();
        if (status.State != FeedState.Idle) _refused = status.State == FeedState.Attention;   // also when found out after the view was left
        if (!_wanted)
        {
            // Left while this run was going on: one more, which is skipped, turns the dot gray.
            if (status.State != FeedState.Idle) _runFeedSoon();
            return;
        }
        // Paused without our limit: the server's firewall refused. The feed waits before it asks again.
        _failed = status.State is FeedState.Retrying or FeedState.Failing || (status.State == FeedState.Paused && !_limitReached());
        _putOff = status.State == FeedState.Paused && _limitReached();
        // The feed has nothing to fetch, yet nothing is shown: what it has saved was not read.
        if (status.State is FeedState.Ok or FeedState.Attention or FeedState.Idle) Read();
        Refresh();
    }

    // ---------------------------------------------------------------- the view

    private void Update()
    {
        if (_wanted == _temperature.IsClimate) return;
        _wanted = _temperature.IsClimate;   // before the feed is told to run: it reads this. Not wanted: the run is skipped, and the dot turns gray
        _failed = false;
        if (_wanted) Read();
        _runFeedSoon();
        Refresh();
    }

    private void TryAgain()
    {
        _failed = false;
        _bytesOfLastRun = _downloadedBytes();
        _runFeedSoon();
        Refresh();
    }

    // Once a second.
    private void OnTicked()
    {
        if (!_wanted) return;
        if (_putOff && !_limitReached() && _temperature.HasRecord)   // lifted: make the check that was put off
        {
            _putOff = false;
            _runFeedSoon();
        }
        if (!_temperature.HasRecord && !IsReading)
        {
            if (_unreadable)
            {
                if (++_ticksSinceRead >= TicksBetweenReads) Read();
            }
            // Nothing is shown and nothing has failed, so the feed must be at work. This starts it when the limit has been
            // lifted, or if it was last asked just before the view was opened again. After a failure its growing wait is left alone,
            // and after a file that could not be used its hourly look for another.
            else if (!_failed && !_refused && !_limitReached()) _runFeedSoon();
        }
        Refresh();
    }

    private void Read()
    {
        if (!_temperature.HasRecord && !IsReading) _ = ReadAsync();
    }

    // Never throws: nothing awaits it.
    private async Task ReadAsync()
    {
        IsReading = true;
        _ticksSinceRead = 0;
        ClimateRecord? record = null;
        try
        {
            record = await Task.Run(_read);
            _unreadable = false;
        }
        catch (Exception ex)
        {
            if (!_unreadable) _log.Warn("The saved climate record could not be read; trying again every few seconds", ex);
            _unreadable = true;
        }
        IsReading = false;
        if (record is not null && !_temperature.HasRecord) ShowRecord(record);   // the feed may have been quicker, with a newer one
        Refresh();
    }

    private void ShowRecord(ClimateRecord record)
    {
        _temperature.Record = record;
        if (StartYear is not { } wanted) return;
        StartYear = null;
        _temperature.SelectedYear = wanted;   // the nearest year the record has
        if (_temperature.SelectedYear != wanted)
            _log.Info($"--climate-year {wanted}: the record has no map for {wanted}; showing the nearest year, {_temperature.SelectedYear}");
    }

    /// <summary>Looks how far the download is (twice a second while there is nothing to show).</summary>
    internal void Poll() => Refresh();

    // The message and Try again, from the state as it is now.
    private void Refresh()
    {
        bool missing = _wanted && !_temperature.HasRecord;
        _poll.IsEnabled = missing;

        long bytes = _downloadedBytes();
        if (_bytesOfLastRun is { } last && bytes != last) _bytesOfLastRun = null;
        long received = _bytesOfLastRun is null ? bytes : 0;
        if (received > 0) _failed = _refused = false;   // the next try, or another file, is under way

        // A download that itself reaches the limit goes on to its end.
        bool paused = missing && received == 0 && !_refused && _limitReached();
        bool failed = _failed && !paused;
        _temperature.ClimateMessage = !_wanted ? null
            : !missing ? KeptMessage(_temperature.Record!)
            : _refused ? RefusedMessage
            : IsReading && !_unreadable ? null   // it takes 30 ms
            : _unreadable ? UnreadableMessage
            : paused ? TemperatureController.PausedMessage
            : failed ? FailedMessage
            : DownloadingMessage(received);
        _temperature.CanTryAgain = missing && failed && !_unreadable;
        _temperature.IsClimateLoading = missing && !_refused && (IsReading || (!paused && !failed));
    }

    private static string DownloadingMessage(long bytes) => string.Create(CultureInfo.InvariantCulture,
        $"Downloading NASA's record: {Math.Min(DownloadMb, Math.Round(bytes / 1e6))} of about {DownloadMb} MB");

    /// <summary>Why the record shown may not be NASA's newest, and the (local) date it is from; null if it is.</summary>
    private string? KeptMessage(ClimateRecord record)
    {
        string? why = _failed ? "Couldn't check for a newer one."
            : _refused ? "NASA's newer file couldn't be used; the app will look for another."
            : _putOff && _limitReached() ? "Not checked today: daily download limit reached."
            : null;
        return why is null ? null : string.Create(CultureInfo.InvariantCulture,
            $"Showing NASA's record from {TimeZoneInfo.ConvertTimeFromUtc(record.DownloadedUtc, _zone):d MMM yyyy}. {why}");
    }

    // ---------------------------------------------------------------- Play

    private void StartOrStopPlay()
    {
        _play.IsEnabled = _temperature.IsPlayingYears;
        _sinceAdvance.Restart();
    }

    private void Play()
    {
        var elapsed = _sinceAdvance.Elapsed;
        _sinceAdvance.Restart();
        _temperature.Advance(elapsed);
    }
}
