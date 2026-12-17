using System.IO;
using System.Windows.Threading;
using EarthWatch3D.App.Controllers;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Temperature.Climate;
using GlobeCore.Feeds;

namespace EarthWatch3D.Tests;

/// <summary>When NASA's record is read, fetched and shown, and what the card says meanwhile.</summary>
public class ClimateControllerTests
{
    /// <summary>Feed, store, scheduler and controller as App wires them, with NASA's two files served by a test handler.</summary>
    private sealed class Wired : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew3d-climateview-" + Guid.NewGuid().ToString("N"));
        private readonly FeedHttp _http;
        public EtagHandler Handler { get; } = new();
        public MainViewModel Vm { get; }
        public ClimateController Controller { get; }
        public FeedScheduler Scheduler { get; }
        public List<FeedStatus> Statuses { get; } = [];

        public Wired()
        {
            Handler.Serve(ClimateFeed.MapUrl, File.ReadAllBytes(ClimateTestRecords.Sample("gistemp_sample.nc.gz")), "\"m\"");
            Handler.Serve(ClimateFeed.TableUrl, File.ReadAllBytes(ClimateTestRecords.Sample("gistemp_global.csv")), "\"t\"");
            var clock = new TestClock(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc));
            var log = new RecordingLog();
            Vm = new MainViewModel(clock, new FakeSettingsStore());
            Vm.Layers.ShowTemperature = true;
            var ui = Dispatcher.CurrentDispatcher;
            _http = new FeedHttp(AppInfo.UserAgent, Handler);
            var store = new ClimateStore(_dir, log);
            ClimateFeed? feed = null;
            FeedScheduler? scheduler = null;
            Controller = new ClimateController(Vm, () => store.LoadWithETags().Record, () => scheduler?.RunSoon(ClimateFeed.FeedName), () => false,
                () => feed?.DownloadedBytes ?? 0, log);
            feed = new ClimateFeed(_http, store, clock, () => Controller.Wanted, () => false, log);
            feed.RecordReady += (_, r) => ui.BeginInvoke(() => Controller.OnRecordReady(r));
            Scheduler = scheduler = new FeedScheduler([feed], clock, log, "idle");
            scheduler.StatusChanged += (_, s) => ui.BeginInvoke(() => { Statuses.Add(s); Controller.OnFeedStatus(s); });
        }

        public void Dispose()
        {
            _http.Dispose();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    private const string Failed = "Couldn't download NASA's record. Still trying.", Paused = "Paused: daily download limit reached",
        Unusable = "NASA's file couldn't be read. The app will look for another.", Showing = "Showing NASA's record from 9 Dec 2026. ",
        NewerUnusable = Showing + "NASA's newer file couldn't be used; the app will look for another.",
        NotChecked = Showing + "Not checked today: daily download limit reached.";
    private static string Downloading(int mb) => $"Downloading NASA's record: {mb} of about 26 MB";

    private sealed class Rig
    {
        private readonly int _ui = Environment.CurrentManagedThreadId;
        private readonly RecordingLog _log = new();
        private volatile ClimateRecord? _saved;
        private int _reads, _readsOnUi;

        public TestClock Clock { get; } = new(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc));
        public MainViewModel Vm { get; }
        public TemperatureViewModel T => Vm.Temperature;
        public ClimateController Controller { get; }
        public IReadOnlyList<string> Warnings => _log.Warnings;
        public IReadOnlyList<string> Infos => _log.Infos;
        public bool Unreadable { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public int Reads => Volatile.Read(ref _reads);
        public int ReadsOnUi => Volatile.Read(ref _readsOnUi);
        public int FeedRuns { get; private set; }
        public bool LimitReached { get; set; }
        public long Bytes { get; set; }

        public Rig(ClimateRecord? saved = null, TimeZoneInfo? zone = null)
        {
            _saved = saved;
            Vm = new MainViewModel(Clock, new FakeSettingsStore());
            Vm.Layers.ShowTemperature = true;
            Controller = new ClimateController(Vm, Read, () => FeedRuns++, () => LimitReached, () => Bytes, _log, zone ?? TimeZoneInfo.Utc);
        }

        private ClimateRecord? Read()
        {
            var saved = _saved;
            if (Environment.CurrentManagedThreadId == _ui) Interlocked.Increment(ref _readsOnUi);
            Interlocked.Increment(ref _reads);
            Hold?.Task.Wait(TimeSpan.FromSeconds(10));
            return Unreadable ? throw new IOException("held") : saved;
        }

        public Task Open() { T.View = TemperatureView.Climate; return Settled(); }
        public Task Settled() => StaAsync.WaitUntil(() => !Controller.IsReading);
        public void Feed(FeedState state) => Controller.OnFeedStatus(
            new FeedStatus("Climate", state, null, state is FeedState.Retrying or FeedState.Failing ? "x" : null, 0, Clock.UtcNow));
        public void Tick() { Clock.UtcNow = Clock.UtcNow.AddSeconds(1); Vm.Tick(); }
    }

    [Fact]
    public void ASavedRecordIsReadOnceOffTheUiThreadWhenClimateIsFirstOpened() => StaAsync.Run(async () =>
    {
        var rig = new Rig(ClimateTestRecords.Full);
        rig.Tick();
        Assert.Equal((0, 0, false), (rig.Reads, rig.FeedRuns, rig.Controller.Wanted));
        rig.T.View = TemperatureView.Climate;
        Assert.True(rig.Controller.Wanted);
        Assert.True(rig.T.IsClimateLoading);
        Assert.Null(rig.T.ClimateMessage);   // it takes 30 ms: nothing to say
        await rig.Settled();
        Assert.Equal(2025, rig.T.SelectedYear);
        Assert.Equal((false, null, 1), (rig.T.IsClimateLoading, rig.T.ClimateMessage, rig.FeedRuns));

        rig.T.View = TemperatureView.Now;
        Assert.False(rig.Controller.Wanted);
        int runs = rig.FeedRuns;
        await rig.Open();
        Assert.Equal((1, 0, runs + 1), (rig.Reads, rig.ReadsOnUi, rig.FeedRuns));   // the feed itself knows when a day has passed
        for (int i = 0; i < 5; i++) rig.Tick();
        Assert.Equal(runs + 1, rig.FeedRuns);
    });

    private static ClimateRecord FourYears => new(ClimateTestRecords.SampleYears, new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void AYearAskedForAtLaunchIsShownWhenTheRecordArrives() => StaAsync.Run(async () =>
    {
        var rig = new Rig(FourYears);
        rig.Controller.StartYear = 1880;
        await rig.Open();
        Assert.Equal(1880, rig.T.SelectedYear);
        Assert.DoesNotContain(rig.Infos, i => i.Contains("nearest"));

        // Asked for once: a view opened again keeps the year the user has moved to.
        rig.T.SelectedYear = 2025;
        rig.T.View = TemperatureView.Now;
        await rig.Open();
        Assert.Equal(2025, rig.T.SelectedYear);
    });

    [Fact]
    public void WhenTheRecordHasNoMapForTheYearTheNearestIsShownAndLogged() => StaAsync.Run(async () =>
    {
        var rig = new Rig(FourYears);
        rig.Controller.StartYear = 1900;   // the sample has 1880, 1881, 2025 and 2026
        await rig.Open();
        Assert.Equal(1881, rig.T.SelectedYear);
        var note = Assert.Single(rig.Infos, i => i.Contains("1900"));
        Assert.Contains("1881", note);

        var late = new Rig(FourYears);
        late.Controller.StartYear = 2100;   // newer than anything the record has
        await late.Open();
        Assert.Equal(2026, late.T.SelectedYear);
    });

    [Fact]
    public void AYearAskedForAtLaunchWaitsForTheRecordThatIsDownloaded() => StaAsync.Run(async () =>
    {
        var rig = new Rig();   // nothing saved yet
        rig.Controller.StartYear = 2026;
        await rig.Open();
        Assert.False(rig.T.HasRecord);
        rig.Controller.OnRecordReady(FourYears);
        Assert.Equal(2026, rig.T.SelectedYear);
        Assert.Equal("2026 so far (Jan–Nov)", rig.T.YearLabel);
    });

    [Fact]
    public void WithNothingSavedItShowsTheDownloadThenTheRecord() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        await rig.Open();
        Assert.Equal((Downloading(0), true, false), (rig.T.ClimateMessage, rig.T.IsClimateLoading, rig.T.CanTryAgain));
        rig.Bytes = 12_300_000;
        rig.Controller.Poll();
        Assert.Equal(Downloading(12), rig.T.ClimateMessage);
        rig.LimitReached = true;             // this very download reached it, but goes on
        rig.Controller.Poll();
        Assert.Equal(Downloading(12), rig.T.ClimateMessage);
        rig.Bytes = 27_600_000;              // never "28 of about 26"
        rig.Controller.Poll();
        Assert.Equal(Downloading(26), rig.T.ClimateMessage);
        rig.Controller.OnRecordReady(ClimateTestRecords.Full);
        rig.Feed(FeedState.Ok);
        Assert.Equal((null, false, 2025), (rig.T.ClimateMessage, rig.T.IsClimateLoading, rig.T.SelectedYear));
    });

    [Fact]
    public void TheProgressFollowsByItself() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        await rig.Open();
        rig.Bytes = 5_000_000;
        await StaAsync.WaitUntil(() => rig.T.ClimateMessage == Downloading(5));
    });

    [Fact]
    public void AFailedDownloadSaysSoAndTryAgainTries() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        await rig.Open();
        rig.Bytes = 7_000_000;
        rig.Feed(FeedState.Retrying);
        Assert.Equal((Failed, true, false), (rig.T.ClimateMessage, rig.T.CanTryAgain, rig.T.IsClimateLoading));
        int runs = rig.FeedRuns;
        rig.Tick();
        rig.Controller.Poll();
        Assert.Equal((Failed, runs), (rig.T.ClimateMessage, rig.FeedRuns));   // the growing wait between tries is left alone

        rig.T.TryAgainCommand.Execute(null);
        Assert.Equal(runs + 1, rig.FeedRuns);
        Assert.Equal((Downloading(0), false), (rig.T.ClimateMessage, rig.T.CanTryAgain));   // not the 7 MB of the last try
        rig.Feed(FeedState.Failing);
        Assert.Equal(Failed, rig.T.ClimateMessage);

        // The scheduler's own next try shows its progress too.
        rig.Bytes = 0;
        rig.Controller.Poll();
        Assert.Equal(Failed, rig.T.ClimateMessage);
        rig.Bytes = 3_000_000;
        rig.Controller.Poll();
        Assert.Equal(Downloading(3), rig.T.ClimateMessage);
    });

    [Fact]
    public void AServerThatRefusesIsAFailureNotTheLimitAndIsNotAskedEverySecond() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        await rig.Open();
        rig.Feed(FeedState.Paused);   // the server's firewall, not our limit
        int runs = rig.FeedRuns;
        rig.Tick();
        Assert.Equal((Failed, true, runs), (rig.T.ClimateMessage, rig.T.CanTryAgain, rig.FeedRuns));
    });

    [Fact]
    public void TheLimitWithNothingSavedSaysPausedUntilItIsLifted() => StaAsync.Run(async () =>
    {
        var rig = new Rig { LimitReached = true };
        await rig.Open();
        Assert.Equal((Paused, false, false), (rig.T.ClimateMessage, rig.T.CanTryAgain, rig.T.IsClimateLoading));
        rig.Feed(FeedState.Paused);
        int runs = rig.FeedRuns;
        rig.Tick();
        Assert.Equal((Paused, runs), (rig.T.ClimateMessage, rig.FeedRuns));
        rig.LimitReached = false;
        rig.Tick();
        Assert.Equal((Downloading(0), runs + 1), (rig.T.ClimateMessage, rig.FeedRuns));
    });

    [Fact]
    public void ALimitOrAFailedCheckNeverHidesSavedMaps() => StaAsync.Run(async () =>
    {
        var rig = new Rig(ClimateTestRecords.Full) { LimitReached = true };
        await rig.Open();
        Assert.Null(rig.T.ClimateMessage);       // not known yet whether a check is due
        rig.Feed(FeedState.Paused);
        rig.Tick();
        Assert.Equal((NotChecked, true), (rig.T.ClimateMessage, rig.T.HasRecord));
        int runs = rig.FeedRuns;
        rig.LimitReached = false;
        for (int i = 0; i < 3; i++) rig.Tick();
        Assert.Equal((null, runs + 1), (rig.T.ClimateMessage, rig.FeedRuns));   // the limit was lifted: the check is made now
        rig.Feed(FeedState.Retrying);
        rig.Tick();
        Assert.Equal(Showing + "Couldn't check for a newer one.", rig.T.ClimateMessage);
        Assert.Equal((2025, false, false), (rig.T.ShownYear!.Year, rig.T.CanTryAgain, rig.T.IsClimateLoading));
        rig.Feed(FeedState.Ok);
        Assert.Null(rig.T.ClimateMessage);
    });

    [Fact]
    public void AFileOfNasasThatCannotBeUsedIsSaidBesideTheSavedMaps() => StaAsync.Run(async () =>
    {
        var rig = new Rig(ClimateTestRecords.Full);
        await rig.Open();
        rig.Feed(FeedState.Attention);
        rig.Tick();
        Assert.Equal((NewerUnusable, false, false), (rig.T.ClimateMessage, rig.T.CanTryAgain, rig.T.IsClimateLoading));
        rig.T.View = TemperatureView.Now;
        Assert.Null(rig.T.ClimateMessage);
        await rig.Open();
        Assert.Equal(NewerUnusable, rig.T.ClimateMessage);   // still so until the feed says otherwise
        rig.Feed(FeedState.Retrying);
        Assert.Equal(Showing + "Couldn't check for a newer one.", rig.T.ClimateMessage);
        rig.Feed(FeedState.Attention);
        rig.Controller.OnRecordReady(ClimateTestRecords.Full);
        rig.Feed(FeedState.Ok);
        Assert.Null(rig.T.ClimateMessage);

        rig.T.View = TemperatureView.Now;      // found out after the view was left
        rig.Feed(FeedState.Attention);
        rig.Feed(FeedState.Idle);
        await rig.Open();
        Assert.Equal(NewerUnusable, rig.T.ClimateMessage);
    });

    [Fact]
    public void AFileOfNasasThatCannotBeReadWithNothingSavedIsSaidAndNotAskedForEverySecond() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        await rig.Open();
        rig.Bytes = 26_000_000;
        rig.Controller.Poll();
        rig.LimitReached = true;       // by this download: the reason there is no map is still the file
        rig.Feed(FeedState.Attention);
        Assert.Equal((Unusable, false, false), (rig.T.ClimateMessage, rig.T.CanTryAgain, rig.T.IsClimateLoading));
        rig.LimitReached = false;
        await rig.Settled();
        int runs = rig.FeedRuns;
        for (int i = 0; i < 5; i++) rig.Tick();
        Assert.Equal((Unusable, runs), (rig.T.ClimateMessage, rig.FeedRuns));

        rig.Bytes = 0;                 // the next look: first nothing is received, then another file
        rig.Controller.Poll();
        Assert.Equal(Unusable, rig.T.ClimateMessage);
        rig.Bytes = 4_000_000;
        rig.Controller.Poll();
        Assert.Equal((Downloading(4), true), (rig.T.ClimateMessage, rig.T.IsClimateLoading));
    });

    [Fact]
    public void TheDateOnTheCardIsTheLocalOne() => StaAsync.Run(async () =>
    {
        // 02:00 UTC on the 16th is still the evening of the 15th six hours west.
        var record = ClimateTestRecords.Full with { DownloadedUtc = new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc) };
        var rig = new Rig(record, TimeZoneInfo.CreateCustomTimeZone("west", TimeSpan.FromHours(-6), null, null));
        await rig.Open();
        rig.Feed(FeedState.Retrying);
        Assert.StartsWith("Showing NASA's record from 15 Dec 2026. ", rig.T.ClimateMessage);
    });

    [Fact]
    public void ANewerRecordReplacesTheOldOneButAReadThatEndsLaterDoesNot() => StaAsync.Run(async () =>
    {
        var rig = new Rig(ClimateTestRecords.UpTo(2020)) { Hold = new() };
        rig.T.View = TemperatureView.Climate;
        await StaAsync.WaitUntil(() => rig.Reads == 1);
        rig.Controller.OnRecordReady(ClimateTestRecords.Full);
        rig.Hold!.SetResult();
        await rig.Settled();
        Assert.Equal(2026, rig.T.LastYear);

        rig.T.View = TemperatureView.Now;      // one that comes after leaving is kept for the next opening
        rig.Controller.OnRecordReady(ClimateTestRecords.UpTo(2025));
        await rig.Open();
        Assert.Equal(2025, rig.T.LastYear);
    });

    [Fact]
    public void AFileThatCannotBeReadRightNowIsReadAgain() => StaAsync.Run(async () =>
    {
        var rig = new Rig(ClimateTestRecords.Full) { Unreadable = true };
        await rig.Open();
        const string Trying = "Couldn't open the saved record. Trying again.";
        Assert.Equal(Trying, rig.T.ClimateMessage);
        for (int i = 0; i < 10; i++)
        {
            rig.Tick();
            Assert.Equal(Trying, rig.T.ClimateMessage);
            await rig.Settled();
        }
        Assert.Equal(3, rig.Reads);      // every five seconds
        Assert.Single(rig.Warnings);     // and said once
        rig.Unreadable = false;
        for (int i = 0; i < 5; i++) { rig.Tick(); await rig.Settled(); }
        Assert.Equal((null, true, 4), (rig.T.ClimateMessage, rig.T.HasRecord, rig.Reads));
    });

    [Fact]
    public void LeavingTurnsTheDotGrayAndSaysNothing() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        await rig.Open();
        int runs = rig.FeedRuns;
        rig.T.View = TemperatureView.Now;
        Assert.Equal((null, false, false), (rig.T.ClimateMessage, rig.T.CanTryAgain, rig.T.IsClimateLoading));
        Assert.Equal(++runs, rig.FeedRuns);    // this run is skipped, which turns the dot gray
        rig.Feed(FeedState.Retrying);          // a run that was going on ends now: one more
        Assert.Equal(++runs, rig.FeedRuns);
        rig.Feed(FeedState.Idle);
        rig.Tick();
        Assert.Equal((runs, null), (rig.FeedRuns, rig.T.ClimateMessage));
    });

    [Fact]
    public void PlayRunsOnTheClockUntilPaused() => StaAsync.Run(async () =>
    {
        var rig = new Rig(ClimateTestRecords.Full);
        await rig.Open();
        rig.T.SelectedYear = 1950;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        rig.T.PlayYearsCommand.Execute(null);
        await StaAsync.WaitUntil(() => rig.T.SelectedYear >= 1953);
        Assert.InRange(rig.T.SelectedYear, 1953, 1950 + (int)(sw.Elapsed.TotalSeconds * 4) + 1);
        Assert.True(sw.ElapsedMilliseconds >= 740, $"three years after {sw.ElapsedMilliseconds} ms");
        rig.T.PlayYearsCommand.Execute(null);
        int at = rig.T.SelectedYear;
        await Task.Delay(400);
        Assert.Equal(at, rig.T.SelectedYear);
    });

    [Fact]
    public void FeedStoreAndControllerTogetherWithTheRealScheduler() => StaAsync.Run(async () =>
    {
        using var w = new Wired();
        var t = w.Vm.Temperature;
        await w.Scheduler.TickAsync(default);
        Assert.Empty(w.Handler.Requests);        // in Now nothing is asked

        t.View = TemperatureView.Climate;
        await StaAsync.WaitUntil(() => !w.Controller.IsReading);
        await w.Scheduler.TickAsync(default);
        await StaAsync.WaitUntil(() => t.HasRecord && w.Statuses.LastOrDefault()?.State == FeedState.Ok);
        Assert.Equal((2, 2025, null), (w.Handler.Requests.Count, t.SelectedYear, t.ClimateMessage));

        t.View = TemperatureView.Now;
        await w.Scheduler.TickAsync(default);
        await StaAsync.WaitUntil(() => w.Statuses[^1].State == FeedState.Idle);

        // Open again, checked less than a day ago: nothing is asked, and the dot is green and says from when the record is.
        t.View = TemperatureView.Climate;
        await w.Scheduler.TickAsync(default);
        await StaAsync.WaitUntil(() => w.Statuses[^1].State == FeedState.Ok);
        Assert.Contains("NASA GISTEMP to Nov 2026, checked 15 Dec 2026", StatusViewModel.TooltipFor(w.Statuses[^1]));
        Assert.Equal(2, w.Handler.Requests.Count);
        t.View = TemperatureView.Now;
    });

    [Fact]
    public void AnUnreadableFileWithTheRealSchedulerIsDownloadedOnce() => StaAsync.Run(async () =>
    {
        using var w = new Wired();
        var t = w.Vm.Temperature;
        w.Handler.Serve(ClimateFeed.MapUrl, [1, 2, 3], "\"bad\"");
        for (int opening = 1; opening <= 3; opening++)
        {
            t.View = TemperatureView.Climate;
            await StaAsync.WaitUntil(() => !w.Controller.IsReading);
            await w.Scheduler.TickAsync(default);
            await StaAsync.WaitUntil(() => w.Statuses.LastOrDefault()?.State == FeedState.Attention);
            Assert.Equal((Unusable, false), (t.ClimateMessage, t.CanTryAgain));
            t.View = TemperatureView.Now;
            await w.Scheduler.TickAsync(default);
            await StaAsync.WaitUntil(() => w.Statuses[^1].State == FeedState.Idle);
        }
        Assert.Equal([null, "\"bad\"", "\"bad\""], w.Handler.Requests.Where(r => r.Url == ClimateFeed.MapUrl.ToString()).Select(r => r.IfNoneMatch));
    });

    [Fact]
    public void LeavingAndReturningDuringTheDownloadKeepsAndShowsTheRecord() => StaAsync.Run(async () =>
    {
        using var w = new Wired();
        using var gate = new ManualResetEventSlim();
        var t = w.Vm.Temperature;
        w.Handler.Answered = url => { if (url == ClimateFeed.MapUrl.ToString()) gate.Wait(TimeSpan.FromSeconds(10)); };
        t.View = TemperatureView.Climate;
        await StaAsync.WaitUntil(() => !w.Controller.IsReading);
        var run = w.Scheduler.TickAsync(default);
        await StaAsync.WaitUntil(() => w.Handler.Count(ClimateFeed.MapUrl) == 1);
        t.View = TemperatureView.Now;
        t.View = TemperatureView.Climate;
        await StaAsync.WaitUntil(() => !w.Controller.IsReading);
        Assert.Equal((Downloading(0), false), (t.ClimateMessage, t.HasRecord));
        gate.Set();
        await run;
        await StaAsync.WaitUntil(() => w.Statuses.Count > 0);
        Assert.Equal((2025, null, 2, FeedState.Ok), (t.SelectedYear, t.ClimateMessage, w.Handler.Requests.Count, w.Statuses[^1].State));
        t.View = TemperatureView.Now;
    });
}
