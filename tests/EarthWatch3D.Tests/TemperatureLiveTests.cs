using System.IO;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Feeds;
using GlobeCore.Time;
using Xunit.Abstractions;

namespace EarthWatch3D.Tests;

/// <summary>
/// Talks to the real NOAA and NASA servers (about 27 MB for NASA's file, 1 MB for NOAA's map). Each test keeps what it
/// downloads in a temporary folder and removes it. Run on request only (<c>Category=Network</c>).
/// </summary>
public class TemperatureLiveTests(ITestOutputHelper output)
{
    private sealed class SystemClock : IClock { public DateTime UtcNow => DateTime.UtcNow; }

    private static string TempFolder() => Path.Combine(Path.GetTempPath(), "ew3d-live-" + Guid.NewGuid().ToString("N"));

    private static void Remove(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    [Trait("Category", "Network")]
    public async Task NoaaAnswersWithTheCurrentHoursMapInARealisticRange()
    {
        var dir = TempFolder();
        try
        {
            var clock = new SystemClock();
            using var http = new FeedHttp(AppInfo.UserAgent);
            var store = new TemperatureStore(dir, clock, new RecordingLog());
            var feed = new TemperatureFeed(http, store, clock, () => true, () => false, () => clock.UtcNow, () => 0, new RecordingLog());
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));

            Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(cts.Token));
            var hour = GfsFile.NearestHour(clock.UtcNow);
            var map = store.TryGet(hour);
            Assert.NotNull(map);
            output.WriteLine($"{map.ValidUtc:yyyy-MM-dd HH:mm} UTC, from the {map.RunUtc:yyyy-MM-dd HH:mm} UTC run; {feed.StatusNote}");
            Assert.Equal(hour, map.ValidUtc);

            double min = double.MaxValue, max = double.MinValue;
            var grid = map.Grid;
            for (int r = 0; r < grid.Height; r++)
                for (int c = 0; c < grid.Width; c++)
                {
                    double v = grid.Nearest(-90 + 180.0 * r / (grid.Height - 1), -180 + 360.0 * c / grid.Width);
                    Assert.True(double.IsFinite(v), $"row {r}, column {c} has no value");
                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
            output.WriteLine($"{grid.Width} x {grid.Height} values from {min:0.0} to {max:0.0} °C");
            Assert.InRange(min, -95, 60);
            Assert.InRange(max, -95, 60);
        }
        finally { Remove(dir); }
    }

    [Fact]
    [Trait("Category", "Network")]
    public async Task NasasRecordHasOurLastCompleteYearWithinTwoHundredthsOfADegreeOfItsOwnTable()
    {
        var dir = TempFolder();
        try
        {
            var clock = new SystemClock();
            using var http = new FeedHttp(AppInfo.UserAgent, timeout: TimeSpan.FromMinutes(10), maxBodyBytes: 100 * 1000 * 1000);
            var store = new ClimateStore(dir, new RecordingLog());
            var feed = new ClimateFeed(http, store, clock, () => true, () => false, new RecordingLog());
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

            Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(cts.Token));
            output.WriteLine($"{feed.DownloadedBytes:N0} bytes for the map file; {feed.StatusNote}");
            var record = store.Load();
            Assert.NotNull(record);
            var last = record.Years.Last(y => !y.IsPartial);
            Assert.NotNull(last.GlobalMeanC);

            double sum = 0, weight = 0, min = double.MaxValue, max = double.MinValue;
            for (int r = 0; r < 90; r++)
            {
                double lat = -89 + 2.0 * r, w = Math.Cos(lat * Math.PI / 180);
                for (int c = 0; c < 180; c++)
                {
                    double v = last.Map.Nearest(lat, -179 + 2.0 * c);
                    if (double.IsNaN(v)) continue;
                    sum += v * w;
                    weight += w;
                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
            }
            double ours = sum / weight;
            output.WriteLine($"{record.Years.Count} years, {record.Years[0].Year} to {record.Years[^1].Label}; last complete year {last.Year}: "
                             + $"our mean {ours:+0.000;-0.000} °C, NASA's table {last.GlobalMeanC:+0.000;-0.000} °C; squares from {min:+0.0;-0.0} to {max:+0.0;-0.0} °C");
            Assert.Equal(last.GlobalMeanC!.Value, ours, 0.02);
        }
        finally { Remove(dir); }
    }
}
