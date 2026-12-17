using System.Net.Http;
using System.IO;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Feeds;

namespace EarthWatch3D.Tests;

public sealed class TemperatureFeedTests : IDisposable
{
    private const string Base = "https://noaa-gfs-bdp-pds.s3.amazonaws.com/";
    private static readonly DateTime H15 = new(2026, 12, 15, 15, 0, 0, DateTimeKind.Utc);
    private static DateTime Hour(int h) => new(2026, 12, 15, h, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew3d-tfeed-" + Guid.NewGuid().ToString("N"));
    private readonly SampleHttpHandler _handler = new();
    private readonly FeedHttp _http;
    private readonly TestClock _clock = new(new DateTime(2026, 12, 15, 19, 20, 0, DateTimeKind.Utc));
    private readonly RecordingLog _log = new();
    private readonly TemperatureStore _store;
    private readonly TemperatureFeed _feed;
    private readonly List<DateTime> _ready = [];
    private bool _wanted = true;
    private Func<bool> _paused = () => false;
    private Func<DateTime> _display = () => H15;
    private int _ahead;

    public TemperatureFeedTests()
    {
        Directory.CreateDirectory(_dir);
        _http = new FeedHttp(AppInfo.UserAgent, _handler);
        _store = new TemperatureStore(Path.Combine(_dir, "store"), _clock, _log);
        _feed = new TemperatureFeed(_http, _store, _clock, () => _wanted, () => _paused(), () => _display(), () => _ahead, _log);
        _feed.MapReady += (_, h) => { Assert.NotNull(_store.TryGet(h)); _ready.Add(h); };
    }

    public void Dispose() { _http.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static string DataUrl(int runHour, int lead) =>
        $"{Base}gfs.20261215/{runHour:00}/atmos/gfs.t{runHour:00}z.pgrb2.0p25.f{lead:000}";

    /// <summary>Makes a run's file for one lead available (its index and its temperature record).</summary>
    private void Serve(int runHour, int lead, byte[]? message = null)
    {
        var file = Path.Combine(_dir, $"m{runHour:00}_{lead:000}.grib2");
        File.WriteAllBytes(file, message ?? GfsSamples.Message(runHour, lead));
        var length = new FileInfo(file).Length;
        var d = $"d=20261215{runHour:00}";
        _handler.Map(DataUrl(runHour, lead), file);
        _handler.MapText(DataUrl(runHour, lead) + ".idx",
            $"1:0:{d}:APTMP:2 m above ground:anl:\n" + $"2:0:{d}:TMP:2 m above ground:{lead} hour fcst:\n3:{length}:{d}:RH:2 m above ground:{lead} hour fcst:\n");
    }

    private IEnumerable<string> Data => _handler.Requests.Where(r => !r.EndsWith(".idx", StringComparison.Ordinal));

    [Fact]
    public async Task StoresTheDisplayedHourAndRaisesMapReadyOnce()
    {
        Serve(12, 3);
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.True(_store.Has(H15));
        Assert.Equal([H15], _ready);
        Assert.Equal("Last downloaded: 15 Dec 15:00 UTC, from the 12:00 UTC run", _feed.StatusNote);
        Assert.Equal("Temperature", _feed.Name);
        Assert.Equal(TimeSpan.FromMinutes(1), _feed.Interval);
        // The index, then only the record.
        Assert.Equal([DataUrl(12, 3) + ".idx", DataUrl(12, 3)], _handler.Requests);
    }

    [Fact]
    public async Task NotWantedIsSkippedWithNoRequest()
    {
        _wanted = false;
        Assert.Equal(FeedRunResult.Skipped, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Empty(_handler.Requests);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task OldMapsAreDeletedAlsoWhileOffOrPausedButLookedForOnlyOnceAnHour(bool off)
    {
        _wanted = !off;
        _paused = () => !off;
        string Old(string hour) { var f = Path.Combine(_dir, "store", $"gfs_{hour}.grib2"); File.WriteAllBytes(f, [0]); return f; }
        var (first, kept) = (Old("2026120810"), Old("2026121510"));
        await _feed.RunOnceAsync(CancellationToken.None);
        Assert.False(File.Exists(first));
        Assert.True(File.Exists(kept));

        var second = Old("2026120811");
        _clock.UtcNow = _clock.UtcNow.AddMinutes(59);
        await _feed.RunOnceAsync(CancellationToken.None);
        Assert.True(File.Exists(second));
        _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
        await _feed.RunOnceAsync(CancellationToken.None);
        Assert.False(File.Exists(second));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task WithNowhereToKeepAMapNothingIsDownloaded()
    {
        Serve(12, 3);
        var file = Path.Combine(_dir, "file");
        File.WriteAllText(file, "");
        var feed = new TemperatureFeed(_http, new TemperatureStore(Path.Combine(file, "store"), _clock, _log), _clock,
            () => true, () => false, () => H15, () => 0, _log);
        await Assert.ThrowsAnyAsync<IOException>(() => feed.RunOnceAsync(CancellationToken.None));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task LimitReachedIsPausedWithNoRequest()
    {
        _paused = () => true;
        Assert.Equal(FeedRunResult.Paused, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task LimitReachedBetweenTwoDownloadsStopsThere()
    {
        for (var h = 15; h <= 16; h++) Serve(12, h - 12);
        _ahead = 1;
        _paused = () => _store.Has(H15);
        Assert.Equal(FeedRunResult.Paused, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.True(_store.Has(H15));
        Assert.False(_store.Has(Hour(16)));
        Assert.Single(Data);
    }

    [Fact]
    public async Task NoLongerWantedBetweenTwoDownloadsStopsThere()
    {
        for (var h = 15; h <= 16; h++) Serve(12, h - 12);
        _ahead = 1;
        _feed.MapReady += (_, _) => _wanted = false;
        Assert.Equal(FeedRunResult.Skipped, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.False(_store.Has(Hour(16)));
    }

    [Fact]
    public async Task AStoredHourMakesNoRequestAndIsKeptWhenANewerRunAppears()
    {
        _store.Put(H15, GfsSamples.Message(6, 9));   // from an older run
        Serve(12, 3);
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Empty(_handler.Requests);
        Assert.Empty(_ready);
    }

    [Fact]
    public async Task IndexNotFoundFallsBackToTheNextRun()
    {
        // Hour 15 at 19:20: 12Z f003 has no index (404), so 06Z f009 is used.
        Serve(6, 9);
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.True(_store.Has(H15));
        Assert.Equal(DataUrl(12, 3) + ".idx", _handler.Requests[0]);
        Assert.Equal("Last downloaded: 15 Dec 15:00 UTC, from the 06:00 UTC run", _feed.StatusNote);
    }

    [Fact]
    public async Task EveryRunNotFoundFailsNamingTheHour()
    {
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => _feed.RunOnceAsync(CancellationToken.None));
        Assert.Contains("15:00 UTC", e.Message);
        Assert.Equal(2, _handler.Requests.Count);   // 12Z f003 and 06Z f009; 00Z would be 15 hours ahead
    }

    [Fact]
    public async Task AnotherErrorFailsTheRunWithoutTryingTheNextRun()
    {
        _handler.MapText(DataUrl(12, 3) + ".idx", "garbage");   // not an index
        await Assert.ThrowsAsync<FormatException>(() => _feed.RunOnceAsync(CancellationToken.None));
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task ARecordForAnotherHourIsAFormatException()
    {
        Serve(12, 3, GfsSamples.Sample());   // its valid time is 19:00, not 15:00
        await Assert.ThrowsAsync<FormatException>(() => _feed.RunOnceAsync(CancellationToken.None));
        Assert.False(_store.Has(H15));
        Assert.Empty(_ready);
    }

    [Fact]
    public async Task FetchesAheadButNeverBeyondTheNearestHourToNow()
    {
        for (var h = 15; h <= 20; h++) Serve(12, h - 12);
        _ahead = 3;
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal([Hour(15), Hour(16), Hour(17), Hour(18)], _ready);

        _display = () => Hour(17);
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal([Hour(15), Hour(16), Hour(17), Hour(18), Hour(19)], _ready);

        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.DoesNotContain(Hour(20), _ready);   // 19:20 rounds to 19:00; 20:00 is never fetched
        Assert.DoesNotContain(_handler.Requests, r => r.Contains("f008", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAheadHourThatFailsIsLoggedAndTheRunIsStillOk()
    {
        Serve(12, 3);   // 16:00 has nothing
        _ahead = 2;
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal([H15], _ready);
        Assert.Contains(_log.Warnings, w => w.Contains("16:00", StringComparison.Ordinal));
        Assert.DoesNotContain(_handler.Requests, r => r.Contains("f005", StringComparison.Ordinal));   // stopped, did not go on to 17:00
    }

    [Fact]
    public async Task ADisplayTimeThatMovesIsFollowedInTheSameRun()
    {
        Serve(12, 3); Serve(12, 5);
        _display = () => _store.Has(H15) ? Hour(17) : H15;
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal([H15, Hour(17)], _ready);
    }

    [Fact]
    public async Task ARunStopsAfterTheMostDownloads()
    {
        Assert.Equal(200, TemperatureFeed.MaxDownloadsPerRun);   // the 169 hours of the replay fit in one run
        Assert.Equal(TemperatureFeed.MaxDownloadsPerRun, _feed.DownloadCap);

        for (var h = 7; h <= 11; h++) Serve(6, h - 6);
        for (var h = 12; h <= 19; h++) Serve(12, h - 12);
        var feed = new TemperatureFeed(_http, _store, _clock, () => true, () => false, () => Hour(7), () => 20, _log) { DownloadCap = 12 };
        Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal(12, Data.Count());
        Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal(13, Data.Count());
    }

    [Fact]
    public async Task AsTheAppMakesItARunGoesPastTwelveDownloads()
    {
        for (var h = 7; h <= 11; h++) Serve(6, h - 6);
        for (var h = 12; h <= 19; h++) Serve(12, h - 12);
        _display = () => Hour(7);
        _ahead = 20;
        Assert.Equal(FeedRunResult.Ok, await _feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal(13, _ready.Count);
    }
}
