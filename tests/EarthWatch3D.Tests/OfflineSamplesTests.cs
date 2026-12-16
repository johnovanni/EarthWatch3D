using System.IO;
using System.Net.Http;
using AstroCore.Earth;
using EarthWatch3D.App.Diagnostics;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Feeds;
using EarthWatch3D.Core.Feeds.Eonet;
using EarthWatch3D.Core.Feeds.Gdacs;
using EarthWatch3D.Core.Feeds.Nhc;
using EarthWatch3D.Core.Feeds.Nws;
using EarthWatch3D.Core.Feeds.Usgs;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using EarthWatch3D.Core.Lightning.Glm;
using EarthWatch3D.Core.Lightning.Mtg;
using EarthWatch3D.Core.Storage;
using EarthWatch3D.Core.Temperature.Climate;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Earth.Clouds;
using GlobeCore.Feeds;
using GlobeCore.Storage;

namespace EarthWatch3D.Tests;

/// <summary>Runs every feed once through the --offline-samples handler, as the app does.</summary>
public class OfflineSamplesTests
{
    private static readonly DateTime SampleTime = new(2026, 11, 11, 20, 0, 0, DateTimeKind.Utc);
    private static string SamplesDir => Path.Combine(AppContext.BaseDirectory, "Samples");

    [Fact]
    public void CloudsAreWaitedForWhenSavedOnOrNamedInLayers()
    {
        Assert.False(OfflineSamples.CloudsWanted(false, null));
        Assert.False(OfflineSamples.CloudsWanted(false, ["plates"]));
        Assert.True(OfflineSamples.CloudsWanted(false, ["plates", "Clouds"]));
        Assert.True(OfflineSamples.CloudsWanted(true, null));
    }

    [Fact]
    public void LightningIsWaitedForWhenSavedOnOrNamedInLayers()
    {
        Assert.False(OfflineSamples.LightningWanted(false, null));
        Assert.False(OfflineSamples.LightningWanted(false, ["clouds"]));
        Assert.True(OfflineSamples.LightningWanted(false, ["Lightning"]));
        Assert.True(OfflineSamples.LightningWanted(true, null));
    }

    [Fact]
    public void TemperatureIsWaitedForWhenSavedOnOrNamedInLayers()
    {
        Assert.False(OfflineSamples.TemperatureWanted(false, null));
        Assert.False(OfflineSamples.TemperatureWanted(false, ["clouds"]));
        Assert.True(OfflineSamples.TemperatureWanted(false, ["coastlines", "Temperature"]));
        Assert.True(OfflineSamples.TemperatureWanted(true, null));
    }

    [Fact]
    public async Task OfflineRunHasTheOneTemperatureMap()
    {
        Assert.Contains("gfs_t2m.grib2", OfflineSamples.Files);
        var handler = OfflineSamples.CreateHandler(SamplesDir);
        using var http = new FeedHttp(AppInfo.UserAgent, handler);
        var hour = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
        var clock = new TestClock(hour.AddMinutes(1));
        var dir = Path.Combine(Path.GetTempPath(), "ew3d-offline-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TemperatureStore(dir, clock, new RecordingLog());
            var feed = new TemperatureFeed(http, store, clock, () => true, () => false, () => clock.UtcNow, () => 0, new RecordingLog());
            Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
            var map = store.TryGet(hour);
            Assert.NotNull(map);
            Assert.Equal((hour, hour.AddHours(-7)), (map.ValidUtc, map.RunUtc));

            // Any other hour, before or after, is not there: the same 404 NOAA gives for a file not posted yet.
            foreach (int h in new[] { 13, 18, 20, 26 })
            {
                clock.UtcNow = hour.Date.AddHours(h);
                await Assert.ThrowsAsync<HttpRequestException>(() => feed.RunOnceAsync(CancellationToken.None));
                Assert.Null(store.TryGet(clock.UtcNow));
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void ClimateIsWaitedForOnlyWhenTheRunOpensIt()
    {
        Assert.False(OfflineSamples.ClimateWanted(null));
        Assert.True(OfflineSamples.ClimateWanted(1880));
    }

    [Fact]
    public async Task OfflineRunServesBothOfNasasFiles()
    {
        Assert.Contains("gistemp_sample.nc.gz", OfflineSamples.Files);
        Assert.Contains("gistemp_global.csv", OfflineSamples.Files);
        var handler = OfflineSamples.CreateHandler(SamplesDir);
        using var http = new FeedHttp(AppInfo.UserAgent, handler);
        var clock = new TestClock(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc));
        var dir = Path.Combine(Path.GetTempPath(), "ew3d-offline-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ClimateStore(dir, new RecordingLog());
            var feed = new ClimateFeed(http, store, clock, () => true, () => false, new RecordingLog());
            Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
            var record = store.Load();
            Assert.NotNull(record);
            // The sample has four years: the first two, the last complete one and the year so far.
            Assert.Equal([1880, 1881, 2025, 2026], record.Years.Select(y => y.Year));
            Assert.All(record.Years.Where(y => y.Year != 2026), y => Assert.NotNull(y.GlobalMeanC));
            Assert.Equal(clock.UtcNow, record.DownloadedUtc);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void EverySampleFileExists()
    {
        foreach (var f in OfflineSamples.Files) Assert.True(File.Exists(Path.Combine(SamplesDir, f)), f);
    }

    [Fact]
    public async Task EveryFeedRunsFromTheSamples()
    {
        var handler = OfflineSamples.CreateHandler(SamplesDir);
        using var http = new FeedHttp(AppInfo.UserAgent, handler);
        var clock = new TestClock(SampleTime);
        var log = new RecordingLog();
        var store = new EventStore(clock);
        var paths = new AppPaths(new AppDataRoot(Path.Combine(Path.GetTempPath(), "ew3d-offline-" + Guid.NewGuid().ToString("N"))));
        try
        {
            paths.EnsureCreated();
            var zones = new ZoneCache(http, paths, clock, log);
            IFeed[] feeds =
            [
                new UsgsFeed(http, store, clock, log),
                new GdacsFeed(http, store, clock, log),
                new NhcFeed(http, store, log),
                new NwsFeed(http, store, zones, () => AlertTypes.Warnings, clock, log),
                new EonetFeed(http, store, log),
                new GibsCloudsFeed(http, paths.CloudsDir, clock, () => true, log),
            ];
            foreach (var f in feeds) await f.RunOnceAsync(CancellationToken.None);   // throws if a request 404s
            await zones.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(20));

            var s = store.Snapshot;
            Assert.NotEmpty(s.Earthquakes);
            var nhc = Assert.Single(s.Cyclones, c => c.Id == "nhc:cp042026");
            Assert.NotEmpty(nhc.ForecastTrack);
            Assert.NotEmpty(nhc.Cone);
            var gdacs = Assert.Single(s.Cyclones, c => c.Id == "gdacs:" + OfflineSamples.GdacsSampleEventId);
            Assert.NotEmpty(gdacs.PastTrack);
            // Other GDACS storms keep their own position (empty geometry), not Pena's.
            Assert.All(s.Cyclones.Where(c => c.Source == EventSource.Gdacs && c.Id != gdacs.Id),
                c => { Assert.Empty(c.PastTrack); Assert.NotEqual(gdacs.Location, c.Location); });
            Assert.NotEmpty(s.Alerts);
            Assert.NotEmpty(s.Eonet);
            Assert.True(AnyZoneLoaded(s, zones), "no zone of an active warning was loaded");
            Assert.Contains(handler.Requests, r => r.StartsWith("https://api.weather.gov/zones/", StringComparison.Ordinal));
            Assert.Empty(log.Errors);
            Assert.DoesNotContain(log.Warnings, w => w.Contains("failed", StringComparison.OrdinalIgnoreCase));   // no 404s
        }
        finally
        {
            try { Directory.Delete(paths.Root, true); } catch (IOException) { }
        }
    }

    private static bool AnyZoneLoaded(EventSnapshot s, ZoneCache zones) =>
        s.Alerts.SelectMany(a => a.ZoneIds).Any(z => zones.TryGetCached(z, out var p) && p.Count > 0);

    [Fact]
    public async Task OfflineRunHasLightningAndClouds()
    {
        var handler = OfflineSamples.CreateHandler(SamplesDir);
        using var http = new FeedHttp(AppInfo.UserAgent, handler);
        var clock = new TestClock(SampleTime);
        var log = new RecordingLog();
        var paths = new AppPaths(new AppDataRoot(Path.Combine(Path.GetTempPath(), "ew3d-offline-" + Guid.NewGuid().ToString("N"))));
        try
        {
            paths.EnsureCreated();
            var view = new ViewState { CameraSubPoint = new GeoPosition(0, -75) };
            var buffer = new LightningBuffer();
            var east = new GlmFeed(http, buffer, LightningSensor.GoesEast, clock, view, () => TimeSpan.FromMinutes(15), () => false, () => false, () => true, log);
            Assert.Equal(FeedRunResult.Ok, await east.RunOnceAsync(CancellationToken.None));
            // The 15 min window (19:45-20:00) holds up to 45 of the listing's files, and every one is answered with the
            // same sample .nc (757 flashes). The buffer keeps one flash per sensor, millisecond and 1e-4 degree position,
            // so the repeated files add nothing, and the feed drops flashes more than an hour old (the sample file is from
            // the start of 19 h). What is left is the sample's flashes from 19:00 on, however many files were read.
            List<LightningFlash> sampleFlashes;
            using (var sample = File.OpenRead(Path.Combine(SamplesDir, "glm_g19_sample.nc")))
                sampleFlashes = GlmReader.Read(sample, LightningSensor.GoesEast).ToList();
            Assert.Equal(757, sampleFlashes.Count);
            int expected = sampleFlashes.Count(f => f.TimeUtc >= SampleTime - TimeSpan.FromMinutes(60));
            Assert.InRange(expected, 1, 757);
            Assert.Equal(expected, buffer.Count);
            Assert.Contains(handler.Requests, r => r.StartsWith("https://noaa-goes19.s3.amazonaws.com/GLM-L2-LCFA/", StringComparison.Ordinal));

            // The West bucket answers too: the same listing, with the G18 sample for its files.
            view.CameraSubPoint = new GeoPosition(0, -137);
            var westBuffer = new LightningBuffer();
            var west = new GlmFeed(http, westBuffer, LightningSensor.GoesWest, clock, view, () => TimeSpan.FromMinutes(15), () => false, () => false, () => true, log);
            Assert.Equal(FeedRunResult.Ok, await west.RunOnceAsync(CancellationToken.None));
            Assert.True(westBuffer.Count > 0);
            Assert.Contains(handler.Requests, r => r.StartsWith("https://noaa-goes18.s3.amazonaws.com/GLM-L2-LCFA/", StringComparison.Ordinal));

            CloudImage? ready = null;
            var clouds = new GibsCloudsFeed(http, paths.CloudsDir, clock, () => true, log);
            clouds.ImageReady += (_, image) => ready = image;
            Assert.Equal(FeedRunResult.Ok, await clouds.RunOnceAsync(CancellationToken.None));
            Assert.NotNull(ready);
            Assert.Empty(log.Errors);
            Assert.DoesNotContain(log.Warnings, w => w.Contains("skipped", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(paths.Root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void TheMtgSamplesAreListed()
    {
        Assert.Contains("eumetsat_token.json", OfflineSamples.Files);
        Assert.Contains("mtg_search.json", OfflineSamples.Files);
        Assert.Contains("mtg_lfl_sample.zip", OfflineSamples.Files);
    }

    [Fact]
    public async Task OfflineRunHasMtgLightning()
    {
        var handler = OfflineSamples.CreateHandler(SamplesDir);
        using var http = new FeedHttp(AppInfo.UserAgent, handler);
        // 21:45 on the sample day: the 21:30-21:40 product of mtg_lfl_sample.zip is the newest published.
        var clock = new TestClock(new DateTime(2026, 11, 13, 21, 45, 0, DateTimeKind.Utc));
        var log = new RecordingLog();
        var view = new ViewState { CameraSubPoint = new GeoPosition(10, 15) };
        var buffer = new LightningBuffer();
        var mtg = new MtgFeed(new EumetsatClient(http, clock), buffer, clock, view, () => OfflineSamples.OfflineCredentials,
            () => TimeSpan.FromMinutes(60), () => false, () => true, log);
        Assert.Equal(FeedRunResult.Ok, await mtg.RunOnceAsync(CancellationToken.None));
        Assert.True(buffer.Count > 0);
        Assert.NotNull(buffer.Newest(LightningSensor.Mtg));
        Assert.Contains(handler.Requests, r => r == "https://api.eumetsat.int/token");
        Assert.Contains(handler.Requests, r => r.StartsWith("https://api.eumetsat.int/data/search-products/1.0.0/os?", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, r => r.StartsWith("https://api.eumetsat.int/data/download/1.0.0/collections/", StringComparison.Ordinal));
        Assert.Empty(log.Errors);
        Assert.DoesNotContain(log.Warnings, w => w.Contains("skipped", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OfflineRunsUseFixedDummyCredentials() =>
        Assert.Equal(new EumetsatCredentials("offline", "offline"), OfflineSamples.OfflineCredentials);

    [Fact]
    public void StaleOfflineFoldersAreSwept()
    {
        var temp = Path.Combine(Path.GetTempPath(), "ew3d-sweep-" + Guid.NewGuid().ToString("N"));
        var now = new DateTime(2026, 11, 12, 12, 0, 0, DateTimeKind.Utc);
        try
        {
            string Make(string name, TimeSpan age)
            {
                var d = Directory.CreateDirectory(Path.Combine(temp, name)).FullName;
                File.WriteAllText(Path.Combine(d, "settings.json"), "{}");
                Directory.SetLastWriteTimeUtc(d, now - age);
                return d;
            }
            var stale = Make("EarthWatch3D-offline-aaa", TimeSpan.FromDays(2));
            var fresh = Make("EarthWatch3D-offline-bbb", TimeSpan.FromHours(3));   // maybe another instance running
            var other = Make("SomethingElse-offline-ccc", TimeSpan.FromDays(9));
            var log = new RecordingLog();

            Assert.Equal(1, OfflineSamples.SweepStaleFolders(temp, now, log));

            Assert.False(Directory.Exists(stale));
            Assert.True(Directory.Exists(fresh));
            Assert.True(Directory.Exists(other));
            Assert.Equal(0, OfflineSamples.SweepStaleFolders(Path.Combine(temp, "missing"), now, log));   // never throws
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }
}
