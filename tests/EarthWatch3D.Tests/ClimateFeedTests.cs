using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;
using GlobeCore.Feeds;

namespace EarthWatch3D.Tests;

/// <summary>A server for two files that has ETags and answers 304 to its own (also in a list of them), and notes what it was asked.</summary>
internal sealed class EtagHandler : HttpMessageHandler
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (byte[] Body, string? ETag)> _files = [];
    private readonly Dictionary<string, HttpStatusCode> _failing = [];
    public List<(string Url, string? IfNoneMatch)> Requests { get; } = [];
    /// <summary>Runs after a file's request was answered, before its body is read.</summary>
    public Action<string>? Answered;
    /// <summary>A server that breaks the rules: a 304 does not say which file it is about, or every answer is the whole file.</summary>
    public bool SilentAbout304, IgnoresIfNoneMatch;

    public void Serve(Uri url, byte[] body, string? etag) { lock (_gate) _files[url.ToString()] = (body, etag); }
    public void Fail(Uri url, HttpStatusCode? status) { lock (_gate) { if (status is { } s) _failing[url.ToString()] = s; else _failing.Remove(url.ToString()); } }
    public int Count(Uri url) { lock (_gate) return Requests.Count(r => r.Url == url.ToString()); }
    public string? LastIfNoneMatch(Uri url) { lock (_gate) return Requests.Last(r => r.Url == url.ToString()).IfNoneMatch; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.ToString();
        var sent = request.Headers.TryGetValues("If-None-Match", out var v) ? string.Join(", ", v) : null;
        HttpResponseMessage response;
        lock (_gate)
        {
            Requests.Add((url, sent));
            if (_failing.TryGetValue(url, out var status)) response = new HttpResponseMessage(status);
            else if (!_files.TryGetValue(url, out var file)) response = new HttpResponseMessage(HttpStatusCode.NotFound);
            else if (!IgnoresIfNoneMatch && file.ETag is not null && sent?.Split(", ").Contains(file.ETag) == true)
            {
                response = new HttpResponseMessage(HttpStatusCode.NotModified);
                if (!SilentAbout304) response.Headers.TryAddWithoutValidation("ETag", file.ETag);
            }
            else
            {
                response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.Body) };
                if (file.ETag is not null) response.Headers.TryAddWithoutValidation("ETag", file.ETag);
            }
        }
        response.RequestMessage = request;
        Answered?.Invoke(url);
        return Task.FromResult(response);
    }
}

public sealed class ClimateFeedTests : IDisposable
{
    private static readonly Uri Map = ClimateFeed.MapUrl, Table = ClimateFeed.TableUrl;
    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);
    private static readonly byte[] MapFile = File.ReadAllBytes(Sample("gistemp_sample.nc.gz"));
    private static readonly string TableText = File.ReadAllText(Sample("gistemp_global.csv"));
    private static readonly Lazy<IReadOnlyList<ClimateYear>> Real = new(() => Gistemp.Read(MapFile, TableText));

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew3d-climate-" + Guid.NewGuid().ToString("N"));
    private readonly EtagHandler _handler = new();
    private readonly FeedHttp _http;
    private readonly TestClock _clock = new(new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc));
    private readonly RecordingLog _log = new();
    private readonly ClimateStore _store;
    private readonly ClimateFeed _feed;
    private readonly List<ClimateRecord> _ready = [];
    private bool _wanted = true, _paused;

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ClimateFeedTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_dir);
        _http = new FeedHttp(AppInfo.UserAgent, _handler);
        _store = new ClimateStore(Path.Combine(_dir, "climate"), _log);
        _feed = new ClimateFeed(_http, _store, _clock, () => _wanted, () => _paused, _log);
        _feed.RecordReady += (_, r) => { Assert.NotNull(_store.Load()); _ready.Add(r); };
        _handler.Serve(Map, MapFile, "\"map1\"");
        _handler.Serve(Table, Encoding.UTF8.GetBytes(TableText), "\"table1\"");
    }

    public void Dispose() { _http.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string DataFile => Path.Combine(_dir, "climate", "climate.bin");

    private Task<FeedRunResult> Run() => _feed.RunOnceAsync(CancellationToken.None);

    private static string ChangedTable() => TableText.Replace("2025,1.37,1.25,1.36,1.24,1.07,1.06,1.02,1.17,1.24,1.19,1.21,1.05,1.19",
        "2025,1.37,1.25,1.36,1.24,1.07,1.06,1.02,1.17,1.24,1.19,1.21,1.05,1.25");

    private static void AssertSame(ClimateRecord a, ClimateRecord b)
    {
        Assert.Equal(a.DownloadedUtc, b.DownloadedUtc);
        Assert.Equal(a.Years.Count, b.Years.Count);
        for (var i = 0; i < a.Years.Count; i++)
        {
            Assert.Equal(a.Years[i].Year, b.Years[i].Year);
            Assert.Equal(a.Years[i].Months, b.Years[i].Months);
            Assert.Equal(a.Years[i].LastMonth, b.Years[i].LastMonth);
            Assert.Equal(a.Years[i].IsPartial, b.Years[i].IsPartial);
            Assert.Equal(a.Years[i].Label, b.Years[i].Label);
            Assert.Equal(a.Years[i].GlobalMeanC, b.Years[i].GlobalMeanC);
            for (var r = 0; r < 90; r++)
                for (var c = 0; c < 180; c++)
                {
                    var (lat, lon) = (-89 + 2.0 * r, -179 + 2.0 * c);
                    var (x, y) = (a.Years[i].Map.Nearest(lat, lon), b.Years[i].Map.Nearest(lat, lon));
                    if (double.IsNaN(x)) Assert.True(double.IsNaN(y), $"{a.Years[i].Year} {r},{c} should be a gray square");
                    else Assert.Equal(x, y);
                }
        }
    }

    [Fact]
    public async Task NotWantedIsSkippedWithNoRequest()
    {
        _wanted = false;
        Assert.Equal(FeedRunResult.Skipped, await Run());
        Assert.Empty(_handler.Requests);
        Assert.Equal("Climate", _feed.Name);
        Assert.Equal(TimeSpan.FromHours(1), _feed.Interval);
    }

    [Fact]
    public async Task LimitReachedIsPausedWithNoRequest()
    {
        _paused = true;
        Assert.Equal(FeedRunResult.Paused, await Run());
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task NothingSavedDownloadsBothFilesAndKeepsOnlyTheYearlyMaps()
    {
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Equal([Table.ToString(), Map.ToString()], _handler.Requests.Select(r => r.Url));
        Assert.All(_handler.Requests, r => Assert.Null(r.IfNoneMatch));
        var record = Assert.Single(_ready);
        Assert.Equal([1880, 1881, 2025, 2026], record.Years.Select(y => y.Year));
        Assert.Equal(_clock.UtcNow, record.DownloadedUtc);
        Assert.Equal("NASA GISTEMP to Nov 2026, checked 15 Dec 2026", _feed.StatusNote);
        Assert.Equal(new ClimateETags("\"map1\"", "\"table1\""), _store.ETags);
        Assert.Equal(_clock.UtcNow, _store.CheckedUtc);
        Assert.Equal(MapFile.Length, _feed.DownloadedBytes);

        // Only our computed file, and the time of the check: no raw NetCDF, no temporary file.
        Assert.Equal(["climate.bin", "climate_checked.txt"], Directory.GetFiles(Path.Combine(_dir, "climate")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        AssertSame(record, _store.Load()!);
    }

    [Fact]
    public void TheSavedFileIsSmallerThanTheMapsAsPlainFloats()
    {
        // The real record has 147 years (1880 to 2026): make that many from the sample's, each a different year.
        var many = Enumerable.Range(0, 147).Select(i => Real.Value[i % 3] with { Year = 1880 + i, IsPartial = false, Months = 12, LastMonth = 12 }).ToList();
        _store.Save(new ClimateRecord(many, _clock.UtcNow), "\"a\"", "\"b\"");
        var size = new FileInfo(DataFile).Length;
        _output.WriteLine($"{many.Count} years: {size:N0} bytes saved; as plain floats {many.Count * 16200L * 4:N0}");
        Assert.True(size < many.Count * 16200L * 4 * 7 / 10, $"{size} bytes is not under 70% of the plain floats");
    }

    [Fact]
    public void SaveThenLoadGivesIdenticalValuesGraySquaresAndLabels()
    {
        var saved = new ClimateRecord(Real.Value, new DateTime(2026, 12, 1, 3, 4, 5, DateTimeKind.Utc));
        _store.Save(saved, "\"m\"", null);
        var loaded = new ClimateStore(Path.Combine(_dir, "climate"), _log).Load()!;   // as after a restart
        AssertSame(saved, loaded);
        Assert.Equal(["1880", "1881", "2025", "2026 so far (Jan–Nov)"], loaded.Years.Select(y => y.Label));
        Assert.Contains(loaded.Years.SelectMany(y => Enumerable.Range(0, 180).Select(c => y.Map.Nearest(-89, -179 + 2.0 * c))), double.IsNaN);   // it has gray squares
        Assert.Equal(new ClimateETags("\"m\"", null), _store.ETags);
        Assert.Equal(saved.DownloadedUtc, _store.CheckedUtc);
    }

    [Fact]
    public async Task CheckedUnder24HoursAgoMakesNoRequest()
    {
        await Run();
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(23).AddMinutes(59);
        Assert.Equal(FeedRunResult.Ok, await Run());   // up to date: a green dot, with the note below
        Assert.Empty(_handler.Requests);
        Assert.Single(_ready);
        Assert.Equal("NASA GISTEMP to Nov 2026, checked 15 Dec 2026", _feed.StatusNote);
        _wanted = false;
        Assert.Equal(FeedRunResult.Skipped, await Run());   // the Climate view is closed
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task AHeldFileIsLoggedOnceUntilItCanBeReadAgain()
    {
        await Run();
        _log.Warnings.Clear();
        for (int i = 0; i < 2; i++)
        {
            using (new FileStream(DataFile, FileMode.Open, FileAccess.Read, FileShare.None))
                for (int n = 0; n < 3; n++) Assert.Throws<IOException>(() => _store.LoadWithETags());
            Assert.Equal(i + 1, _log.Warnings.Count);
            Assert.NotNull(_store.Load());
        }
    }

    [Fact]
    public async Task TheTimeOfTheLastCheckSurvivesARestart()
    {
        await Run();
        var feed = new ClimateFeed(_http, new ClimateStore(Path.Combine(_dir, "climate"), _log), _clock, () => true, () => false, _log);
        _handler.Requests.Clear();
        Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
        Assert.Empty(_handler.Requests);
        Assert.Equal("NASA GISTEMP to Nov 2026, checked 15 Dec 2026", feed.StatusNote);
    }

    [Fact]
    public async Task AClockSetBackDoesNotBlockChecks()
    {
        await Run();
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddDays(-30);
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Equal(2, _handler.Requests.Count);
        Assert.Equal(_clock.UtcNow, _store.CheckedUtc);
    }

    [Fact]
    public async Task After24HoursBothETagsAreSentAndTwo304sOnlyUpdateTheCheckTime()
    {
        await Run();
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(24);
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Equal([(Table.ToString(), null), (Map.ToString(), "\"map1\"")], _handler.Requests);
        Assert.Single(_ready);   // nothing changed, so nothing raised
        Assert.Equal(_clock.UtcNow, _store.CheckedUtc);
        Assert.Equal(0, _feed.DownloadedBytes);
        Assert.Equal("NASA GISTEMP to Nov 2026, checked 16 Dec 2026", _feed.StatusNote);
        Assert.Equal(_ready[0].DownloadedUtc, _store.Load()!.DownloadedUtc);
    }

    [Fact]
    public async Task OnlyTheTableChangedKeepsTheMapsAndUpdatesTheMeans()
    {
        await Run();
        var first = _ready[0];
        _handler.Serve(Table, Encoding.UTF8.GetBytes(ChangedTable()), "\"table2\"");
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        Assert.Equal(FeedRunResult.Ok, await Run());

        Assert.Equal([(Table.ToString(), null), (Map.ToString(), "\"map1\"")], _handler.Requests);   // the big file was not downloaded
        Assert.Equal(0, _feed.DownloadedBytes);
        Assert.Equal(2, _ready.Count);
        var now = _ready[1];
        Assert.Equal(_clock.UtcNow, now.DownloadedUtc);
        Assert.Equal(1.19, first.Years.Single(y => y.Year == 2025).GlobalMeanC!.Value, 6);
        Assert.Equal(1.25, now.Years.Single(y => y.Year == 2025).GlobalMeanC!.Value, 6);
        for (var i = 0; i < first.Years.Count; i++)
            for (var r = 0; r < 90; r++)   // the very same maps
                for (var c = 0; c < 180; c++)
                    Assert.Equal(first.Years[i].Map.Nearest(-89 + 2.0 * r, -179 + 2.0 * c), now.Years[i].Map.Nearest(-89 + 2.0 * r, -179 + 2.0 * c));
        Assert.Equal(new ClimateETags("\"map1\"", "\"table2\""), _store.ETags);
        AssertSame(now, _store.Load()!);
    }

    [Fact]
    public async Task ThePartYearsMeanIsNullIfTheTableLacksOneOfItsMonths()
    {
        await Run();
        _handler.Serve(Table, Encoding.UTF8.GetBytes(TableText.Replace("1.24,1.44,1.39,1.54,1.72", "1.24,1.44,***,1.54,1.72")), "\"table2\"");
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        await Run();
        Assert.Null(_ready[1].Years.Single(y => y.Year == 2026).GlobalMeanC);
        Assert.NotNull(_ready[1].Years.Single(y => y.Year == 2025).GlobalMeanC);
    }

    [Fact]
    public async Task ANewMapFileIsReadAgainAndEveryYearReplaced()
    {
        await Run();
        _handler.Serve(Map, MapFile, "\"map2\"");
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        Assert.Equal(FeedRunResult.Ok, await Run());

        Assert.Equal([(Table.ToString(), null), (Map.ToString(), "\"map1\"")], _handler.Requests);   // the small table first, always in full
        Assert.Equal(MapFile.Length, _feed.DownloadedBytes);
        Assert.Equal(2, _ready.Count);
        Assert.NotSame(_ready[0].Years[0], _ready[1].Years[0]);
        Assert.Equal(new ClimateETags("\"map2\"", "\"table1\""), _store.ETags);
        Assert.Equal(_clock.UtcNow, _store.Load()!.DownloadedUtc);
    }

    [Fact]
    public async Task LimitReachedAfterTheTableStopsBeforeTheMapAndKeepsTheOldRecord()
    {
        await Run();
        _handler.Serve(Map, MapFile, "\"map2\"");
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        _handler.Answered = url => { if (url == Table.ToString()) _paused = true; };
        Assert.Equal(FeedRunResult.Paused, await Run());
        Assert.Equal(0, _handler.Count(Map));
        Assert.Single(_ready);
        Assert.Equal(new ClimateETags("\"map1\"", "\"table1\""), _store.ETags);
    }

    [Fact]
    public async Task NoLongerWantedAfterTheTableStopsBeforeTheMap()
    {
        _handler.Answered = url => { if (url == Table.ToString()) _wanted = false; };
        Assert.Equal(FeedRunResult.Skipped, await Run());
        Assert.Equal(1, _handler.Count(Table));
        Assert.Equal(0, _handler.Count(Map));
        Assert.Null(_store.Load());
    }

    [Fact]
    public async Task ALimitReachedByTheMapsOwnBytesStillEndsWithTheRecordSavedAnnouncedAndOk()
    {
        long seen = 0;
        _http.BytesReceived += n => Interlocked.Add(ref seen, n);
        var local = new ClimateFeed(_http, _store, _clock, () => true, () => Interlocked.Read(ref seen) > 20_000, _log);   // the table (13 KB) is under it, the map is over
        var raised = 0;
        local.RecordReady += (_, _) => raised++;
        Assert.Equal(FeedRunResult.Ok, await local.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, raised);
        Assert.NotNull(_store.Load());
        Assert.Equal(new ClimateETags("\"map1\"", "\"table1\""), _store.ETags);
        Assert.True(Interlocked.Read(ref seen) > 20_000);
    }

    [Fact]
    public async Task AnETagTooLongToKeepIsKeptAsNoneAndTheDataIsNotLost()
    {
        _handler.Serve(Map, MapFile, "\"" + new string('x', 600) + "\"");
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Single(_ready);
        Assert.Equal(new ClimateETags(null, "\"table1\""), _store.ETags);
        Assert.Equal(4, _store.Load()!.Years.Count);
    }

    [Fact]
    public async Task AFileThatCannotBeReadRightNowFailsTheRunWithoutDownloadingAnything()
    {
        await Run();
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        _handler.Requests.Clear();
        using (new FileStream(DataFile, FileMode.Open, FileAccess.Read, FileShare.None))   // held, as an antivirus scan might
            await Assert.ThrowsAsync<IOException>(Run);
        Assert.Empty(_handler.Requests);
        Assert.True(File.Exists(DataFile));
        Assert.Single(_ready);
        Assert.Equal(FeedRunResult.Ok, await Run());   // free again: the normal check
    }

    [Fact]
    public async Task AFailedWriteOfTheCheckTimeStillAnnouncesTheSavedRecord()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "climate", "climate_checked.txt"));   // so that writing it fails
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Single(_ready);
        Assert.Equal(4, _store.Load()!.Years.Count);
        Assert.Contains(_log.Warnings, w => w.Contains("time of the check"));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "climate"), "*.tmp"));
    }

    [Fact]
    public void ATemporaryFileIsDeletedWhenTheWriteFails()
    {
        _store.AfterTempWritten = _ => throw new IOException("disk full");
        Assert.Throws<IOException>(() => _store.Save(new ClimateRecord(Real.Value, _clock.UtcNow), null, null));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "climate")));
    }

    [Fact]
    public void TemporaryFilesOverAnHourOldAreDeletedWhenTheStoreIsMade()
    {
        var folder = Path.Combine(_dir, "climate");
        var (old, fresh, other) = (Path.Combine(folder, "climate.bin.aaa.tmp"), Path.Combine(folder, "climate_checked.txt.bbb.tmp"), Path.Combine(folder, "other.tmp"));
        foreach (var f in new[] { old, fresh, other }) File.WriteAllText(f, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddHours(-2));
        _ = new ClimateStore(folder, _log);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));   // may be a save in progress
        Assert.True(File.Exists(other));   // not ours
    }

    [Fact]
    public async Task AFailedDownloadKeepsTheOldRecordAndTheOldCheckTime()
    {
        await Run();
        var checkedAt = _store.CheckedUtc;
        _handler.Fail(Map, HttpStatusCode.InternalServerError);
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        await Assert.ThrowsAsync<HttpRequestException>(Run);
        Assert.Equal(checkedAt, _store.CheckedUtc);
        AssertSame(_ready[0], _store.Load()!);
        Assert.Single(_ready);

        _handler.Fail(Map, null);
        _handler.Fail(Table, HttpStatusCode.ServiceUnavailable);
        _handler.Serve(Map, MapFile, "\"map2\"");
        await Assert.ThrowsAsync<HttpRequestException>(Run);
        Assert.Equal(new ClimateETags("\"map1\"", "\"table1\""), _store.ETags);
    }

    // ---------------------------------------------------------------- files of NASA's that the app refuses

    private static byte[] HalfAMap => MapFile[..(MapFile.Length / 2)];
    private const string RefusedNote = "NASA's newer file couldn't be used; keeping the record to Nov 2026, checked ";

    /// <summary>The app closed and started again: nothing is known but what is on disk.</summary>
    private ClimateFeed Restarted() => new(_http, new ClimateStore(Path.Combine(_dir, "climate"), _log), _clock, () => _wanted, () => _paused, _log);

    private async Task<(FeedRunResult Result, int Maps)> After(double hours, ClimateFeed? feed = null)
    {
        _clock.UtcNow = _clock.UtcNow.AddHours(hours);
        int before = _handler.Count(Map);
        var result = await (feed ?? _feed).RunOnceAsync(CancellationToken.None);
        return (result, _handler.Count(Map) - before);
    }

    [Fact]
    public async Task AMapThatCannotBeReadIsDownloadedOnceAlsoAfterARestartAndTheNextOneIsTriedAtOnce()
    {
        await Run();
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        Assert.Equal((FeedRunResult.Attention, 1), await After(25));
        Assert.Equal(HalfAMap.Length, _feed.DownloadedBytes);
        Assert.Equal(RefusedNote + "16 Dec 2026", _feed.StatusNote);
        Assert.Equal(new ClimateETags("\"map1\"", "\"table1\""), _store.ETags);
        AssertSame(_ready[0], _store.Load()!);

        Assert.Equal((FeedRunResult.Attention, 0), await After(2));          // asked today
        var restarted = Restarted();
        Assert.Equal((FeedRunResult.Attention, 0), await After(1, restarted));   // not a green dot
        Assert.Equal(RefusedNote + "16 Dec 2026", restarted.StatusNote);

        foreach (var feed in new[] { _feed, Restarted() })
        {
            Assert.Equal((FeedRunResult.Attention, 1), await After(25, feed));   // asked, and not downloaded
            Assert.Equal("\"map1\", \"map2\"", _handler.LastIfNoneMatch(Map));
            Assert.Equal(0, feed.DownloadedBytes);
            Assert.StartsWith(RefusedNote, feed.StatusNote);
        }
        Assert.Single(_ready);

        _handler.Serve(Map, MapFile, "\"map3\"");
        Assert.Equal((FeedRunResult.Ok, 1), await After(25));
        Assert.Equal((2, "\"map3\""), (_ready.Count, _store.ETags.Map));
        Assert.StartsWith("NASA GISTEMP to Nov 2026, checked", _feed.StatusNote);
        Assert.Equal((FeedRunResult.Ok, 1), await After(25, Restarted()));
        Assert.Equal("\"map3\"", _handler.LastIfNoneMatch(Map));              // the refused one is forgotten
    }

    [Fact]
    public async Task WhenNasaPutsTheSavedFileBackTheRecordIsCurrentAgainWithoutADownload()
    {
        await Run();
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        await After(25);
        _handler.Serve(Map, MapFile, "\"map1\"");
        Assert.Equal((FeedRunResult.Ok, 1), await After(25));
        Assert.Equal(0, _feed.DownloadedBytes);
        Assert.StartsWith("NASA GISTEMP to Nov 2026, checked 17 Dec", _feed.StatusNote);
        Assert.Equal((FeedRunResult.Ok, 0), await After(1, Restarted()));
        await After(25);
        Assert.Equal("\"map1\"", _handler.LastIfNoneMatch(Map));
    }

    [Fact]
    public async Task A304ThatDoesNotSayWhichFileItMeansNeverCountsAsCurrent()
    {
        await Run();
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        await After(25);
        _handler.SilentAbout304 = true;
        Assert.Equal((FeedRunResult.Attention, 1), await After(25));
        Assert.StartsWith(RefusedNote, _feed.StatusNote);
    }

    [Fact]
    public async Task WithNothingSavedARefusedMapIsAskedAboutAgainButNotDownloadedAgain()
    {
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        Assert.Equal((FeedRunResult.Attention, 1), await After(0));
        Assert.Equal("NASA's file couldn't be read, checked 15 Dec 2026", _feed.StatusNote);
        foreach (var feed in new[] { _feed, Restarted() })
        {
            Assert.Equal((FeedRunResult.Attention, 1), await After(1, feed));   // there is nothing to show: looking costs 13 KB
            Assert.Equal(("\"map2\"", 0), (_handler.LastIfNoneMatch(Map), feed.DownloadedBytes));
        }
        _handler.Serve(Map, MapFile, "\"map3\"");
        Assert.Equal((FeedRunResult.Ok, 1), await After(1));
        Assert.Single(_ready);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task ARefusedMapWithoutAnETagIsDownloadedAtMostOnceADay(bool saved)
    {
        if (saved) await Run();
        _handler.Serve(Map, HalfAMap, null);
        Assert.Equal((FeedRunResult.Attention, 1), await After(25));
        foreach (var feed in new[] { _feed, Restarted() }) Assert.Equal((FeedRunResult.Attention, 0), await After(11, feed));
        Assert.Equal((FeedRunResult.Attention, 1), await After(2.1));
        Assert.Equal(saved ? "\"map1\"" : null, _handler.LastIfNoneMatch(Map));
    }

    [Fact]
    public async Task AServerThatSendsTheRefusedMapAgainAnywayIsNotAskedForItEveryHour()
    {
        _handler.IgnoresIfNoneMatch = true;
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        await After(0);
        Assert.Equal((FeedRunResult.Attention, 1), await After(1));
        Assert.Equal((FeedRunResult.Attention, 0), await After(1));
        Assert.Equal((FeedRunResult.Attention, 0), await After(22));
    }

    [Theory]
    [InlineData("<html>Maintenance</html>", true)]
    [InlineData("Year,Jan\n1880,1", true)]
    [InlineData("<html>Maintenance</html>", false)]
    [InlineData("\u00ff", false)]   // written as Latin-1 below: not UTF-8
    public async Task ATableThatCannotBeReadStopsBeforeTheMapIsAskedFor(string text, bool saved)
    {
        if (saved) await Run();
        _handler.Serve(Table, Encoding.Latin1.GetBytes(text), "\"table2\"");
        _handler.Serve(Map, MapFile, "\"map2\"");
        Assert.Equal((FeedRunResult.Attention, 0), await After(25));
        Assert.Equal(saved ? RefusedNote + "16 Dec 2026" : "NASA's file couldn't be read, checked 16 Dec 2026", _feed.StatusNote);
        Assert.Equal(saved ? new ClimateETags("\"map1\"", "\"table1\"") : default, _store.ETags);

        _handler.Serve(Table, Encoding.UTF8.GetBytes(TableText), "\"table3\"");
        Assert.Equal((FeedRunResult.Ok, 1), await After(1));   // the map was not refused: it is tried at the next look
    }

    [Fact]
    public async Task AMapRefusedByAnotherVersionOfTheAppIsTriedAgain()
    {
        await Run();
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        await After(25);
        var marker = Path.Combine(_dir, "climate", "climate_refused.txt");
        var text = File.ReadAllText(marker);
        Assert.StartsWith(AppInfo.Version, text);
        File.WriteAllText(marker, "0.9" + text[AppInfo.Version.Length..]);
        _handler.Serve(Map, MapFile, "\"map2\"");   // as if this version can read it
        Assert.Equal((FeedRunResult.Ok, 1), await After(1, Restarted()));
        Assert.Equal("\"map2\"", _store.ETags.Map);

        File.WriteAllText(marker, "nonsense");
        Assert.Equal((FeedRunResult.Ok, 0), await After(1, Restarted()));
    }

    [Fact]
    public async Task AnIncompleteFileIsBetterThanNothingOnceTheSavedRecordIsGone()
    {
        var more = Real.Value.Take(3).Append(Real.Value[3] with { Year = 2027, Months = 1, LastMonth = 1 }).ToList();
        _store.Save(new ClimateRecord(more, _clock.UtcNow), "\"old\"", null);
        Assert.Equal((FeedRunResult.Attention, 1), await After(25));
        Assert.Equal((FeedRunResult.Attention, 1), await After(25));
        Assert.Equal("\"old\", \"map1\"", _handler.LastIfNoneMatch(Map));
        File.Delete(DataFile);
        Assert.Equal((FeedRunResult.Ok, 1), await After(1));
        Assert.Null(_handler.LastIfNoneMatch(Map));
        Assert.Equal("2026 so far (Jan–Nov)", _store.Load()!.Years[^1].Label);
    }

    [Fact]
    public async Task ARefusedMapIsRememberedWhileTheAppRunsEvenIfThatCannotBeWritten()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "climate", "climate_refused.txt"));   // so that writing it fails
        _handler.Serve(Map, HalfAMap, "\"map2\"");
        Assert.Equal((FeedRunResult.Attention, 1), await After(0));
        Assert.Equal((FeedRunResult.Attention, 1), await After(1));
        Assert.Equal(0, _feed.DownloadedBytes);
    }

    [Fact]
    public async Task TheLimitDoesNotPauseACheckThatIsNotDue()
    {
        await Run();
        _paused = true;
        Assert.Equal((FeedRunResult.Ok, 0), await After(23));
        Assert.Equal((FeedRunResult.Paused, 0), await After(2));
    }

    [Fact]
    public async Task TheDateOfTheSavedDownloadIsTheDateTheMapsLastChangedNotTheLastCheck()
    {
        Assert.Null(_store.DownloadedUtc);
        await Run();
        var downloaded = _clock.UtcNow;
        Assert.Equal(downloaded, _store.DownloadedUtc);

        _clock.UtcNow = downloaded.AddDays(2);   // due: both files answer 304, which only moves the time of the check
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Equal(_clock.UtcNow, _store.CheckedUtc);
        Assert.Equal(downloaded, _store.DownloadedUtc);

        File.WriteAllBytes(DataFile, [1, 2, 3]);   // a file that is not one: nothing saved, as for Load
        Assert.Null(_store.DownloadedUtc);
    }

    [Fact]
    public async Task ADamagedSavedFileIsDeletedAndFetchedAgainWithoutETags()
    {
        await Run();
        var bytes = File.ReadAllBytes(DataFile);
        bytes[bytes.Length / 2] ^= 0xFF;
        bytes[bytes.Length / 2 + 1] ^= 0xFF;
        File.WriteAllBytes(DataFile, bytes[..(bytes.Length - 40)]);
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddMinutes(5);   // not due: the damage is found by the first look, as after a restart
        var feed = new ClimateFeed(_http, _store, _clock, () => true, () => false, _log);

        Assert.Equal(FeedRunResult.Skipped, await feed.RunOnceAsync(CancellationToken.None));
        Assert.False(File.Exists(DataFile));
        Assert.Contains(_log.Warnings, w => w.Contains("deleted"));
        Assert.Empty(_handler.Requests);
        Assert.Null(_store.CheckedUtc);

        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.All(_handler.Requests, r => Assert.Null(r.IfNoneMatch));
        Assert.Equal(2, _ready.Count);
        Assert.True(File.Exists(DataFile));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("magic")]
    [InlineData("empty")]
    [InlineData("garbage")]
    [InlineData("range")]
    public void AnUnusableFileIsDeletedAndIsNothingSaved(string kind)
    {
        _store.Save(new ClimateRecord(Real.Value, _clock.UtcNow), "\"a\"", "\"b\"");
        var bytes = File.ReadAllBytes(DataFile);
        switch (kind)
        {
            case "version": bytes[8] = 2; break;
            case "magic": bytes[0] = (byte)'X'; break;
            case "empty": bytes = []; break;
            case "garbage": bytes = new byte[5000]; new Random(1).NextBytes(bytes); break;
            case "range": bytes = Rewrite(bytes); break;
        }
        File.WriteAllBytes(DataFile, bytes);
        Assert.Null(_store.Load());
        Assert.False(File.Exists(DataFile));
        Assert.Equal(default, _store.ETags);
        Assert.Null(_store.CheckedUtc);
    }

    /// <summary>The file with the first year's number made absurd, but still valid gzip: only the range check can find it.</summary>
    private static byte[] Rewrite(byte[] file)
    {
        using var input = new System.IO.Compression.GZipStream(new MemoryStream(file, 12, file.Length - 12), System.IO.Compression.CompressionMode.Decompress);
        using var unpacked = new MemoryStream();
        input.CopyTo(unpacked);
        var payload = unpacked.ToArray();
        // 8 bytes of time, two ETags (each 1 + 2 + 3 bytes for a quoted letter), the year count (4 bytes), then the first year's number.
        payload[8 + 2 * (1 + 2 + 3) + 4 + 3] = 0x7F;
        using var output = new MemoryStream();
        output.Write(file, 0, 12);
        using (var gz = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) gz.Write(payload);
        return output.ToArray();
    }

    [Fact]
    public void ASaveThatCannotBeKeptIsRefusedAndLeavesTheOldFile()
    {
        _store.Save(new ClimateRecord(Real.Value, _clock.UtcNow), "\"a\"", null);
        var before = File.ReadAllBytes(DataFile);
        Assert.Throws<ArgumentException>(() => _store.Save(new ClimateRecord([], _clock.UtcNow), null, null));
        Assert.Throws<ArgumentException>(() => _store.Save(new ClimateRecord([Real.Value[1], Real.Value[0]], _clock.UtcNow), null, null));
        Assert.Equal(before, File.ReadAllBytes(DataFile));
        Assert.Equal(["climate.bin", "climate_checked.txt"], Directory.GetFiles(Path.Combine(_dir, "climate")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ANewFileWithFewerCompleteYearsIsNotSavedNorDownloadedAgain()
    {
        // The saved record has one more complete year (2024) than the file NASA now serves.
        var more = Real.Value.Take(3).Append(Real.Value[2] with { Year = 2027 }).Append(Real.Value[3] with { Year = 2028 }).ToList();
        _store.Save(new ClimateRecord(more, _clock.UtcNow.AddDays(-40)), "\"old\"", "\"oldt\"");
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        var before = File.ReadAllBytes(DataFile);

        Assert.Equal(FeedRunResult.Attention, await Run());
        Assert.Equal(before, File.ReadAllBytes(DataFile));
        Assert.Equal(new ClimateETags("\"old\"", "\"oldt\""), _store.ETags);
        Assert.Empty(_ready);
        Assert.Contains("couldn't be used; keeping the record to Nov 2028", _feed.StatusNote);
        Assert.Contains(_log.Warnings, w => w.Contains("complete years"));
        _handler.Requests.Clear();
        _clock.UtcNow = _clock.UtcNow.AddHours(2);
        Assert.Equal(FeedRunResult.Attention, await Run());   // the next look is a day away, not an hour
        Assert.Empty(_handler.Requests);
        Assert.Equal((FeedRunResult.Attention, 1), await After(25));
        Assert.Equal(("\"old\", \"map1\"", 0), (_handler.LastIfNoneMatch(Map), _feed.DownloadedBytes));
    }

    [Fact]
    public async Task ANewFileWhoseNewestMonthIsOlderIsNotSaved()
    {
        // Same number of complete years, but the saved record already has January 2027.
        var jan = Real.Value[3] with { Year = 2027, Months = 1, LastMonth = 1, IsPartial = true };
        var more = Real.Value.Take(3).Append(jan).ToList();
        _store.Save(new ClimateRecord(more, _clock.UtcNow.AddDays(-40)), "\"old\"", "\"oldt\"");
        _clock.UtcNow = _clock.UtcNow.AddHours(25);

        Assert.Equal(FeedRunResult.Attention, await Run());
        Assert.Equal("2027 so far (Jan)", _store.Load()!.Years[^1].Label);
        Assert.Equal(new ClimateETags("\"old\"", "\"oldt\""), _store.ETags);
        Assert.Contains("keeping the record to Jan 2027", _feed.StatusNote);
        Assert.Empty(_ready);
    }

    [Fact]
    public async Task ANewFileWithAMonthMoreIsSaved()
    {
        var shorter = Real.Value.Take(3).Append(Real.Value[3] with { Months = 10, LastMonth = 10 }).ToList();
        _store.Save(new ClimateRecord(shorter, _clock.UtcNow.AddDays(-40)), "\"old\"", "\"oldt\"");
        _clock.UtcNow = _clock.UtcNow.AddHours(25);
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.Equal(11, _store.Load()!.Years[^1].LastMonth);
    }

    [Fact]
    public async Task TheFolderIsMadeAgainIfItWasDeleted()
    {
        Directory.Delete(Path.Combine(_dir, "climate"), true);
        Assert.Equal(FeedRunResult.Ok, await Run());
        Assert.True(File.Exists(DataFile));
    }

    [Fact]
    public async Task WithNowhereToKeepTheRecordNothingIsDownloaded()
    {
        var file = Path.Combine(_dir, "file");
        File.WriteAllText(file, "");
        var feed = new ClimateFeed(_http, new ClimateStore(Path.Combine(file, "climate"), _log), _clock, () => true, () => false, _log);
        await Assert.ThrowsAnyAsync<IOException>(() => feed.RunOnceAsync(CancellationToken.None));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task ReadingAndAveragingRunOnThePoolNotOnTheCallersThread()
    {
        var onPool = new TaskCompletionSource<bool>();
        _feed.RecordReady += (_, _) => onPool.TrySetResult(Thread.CurrentThread.IsThreadPoolThread);
        var caller = new Thread(() => Run().GetAwaiter().GetResult());   // not a pool thread: the 26 MB read must leave it
        caller.Start();
        Assert.True(await onPool.Task);
        caller.Join();
    }

    [Fact]
    public async Task LoadWhileTheFeedSavesGivesAWholeRecordOrNone()
    {
        await Run();
        using var stop = new CancellationTokenSource();
        var bad = 0;
        var reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                if (_store.Load() is { } r && r.Years.Count != 4) Interlocked.Increment(ref bad);
        });
        for (var i = 0; i < 6; i++) _store.Save(new ClimateRecord(Real.Value, _clock.UtcNow.AddMinutes(i)), "\"m\"", "\"t\"");
        stop.Cancel();
        await reader;
        Assert.Equal(0, bad);
        Assert.Empty(_log.Warnings);
    }
}
