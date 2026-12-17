using System.IO;
using System.Net.Http;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Volcanoes;
using GlobeCore.Feeds;

namespace EarthWatch3D.Tests;

public sealed class VolcanoFeedTests
{
    private const string ReportUrl = "https://volcano.si.edu/news/WeeklyVolcanoRSS.xml";
    private const string AlertsUrl = "https://volcanoes.usgs.gov/hans-public/api/volcano/getElevatedVolcanoes";
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);

    private static (VolcanoStore Store, FeedHttp Http) Make(SampleHttpHandler handler)
    {
        var store = new VolcanoStore(new TestClock(Now), VolcanoList.Bundled, null, new RecordingLog());
        return (store, new FeedHttp(AppInfo.UserAgent, handler));
    }

    [Fact]
    public async Task TheReportFeedFillsTheStore()
    {
        var handler = new SampleHttpHandler();
        handler.Map(ReportUrl, Sample("gvp_weekly_rss.xml"));
        var (store, http) = Make(handler);
        using var _ = http;
        var feed = new WeeklyReportFeed(http, store, new RecordingLog());
        Assert.Equal("Volcano reports", feed.Name);
        Assert.Equal(TimeSpan.FromHours(3), feed.Interval);
        Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, store.ReportCount);
        Assert.Equal(23, store.At(Now, live: true).Week!.Items.Count);
    }

    [Fact]
    public async Task TheAlertsFeedFillsTheStore()
    {
        var handler = new SampleHttpHandler();
        handler.Map(AlertsUrl, Sample("usgs_volcano_elevated.json"));
        var (store, http) = Make(handler);
        using var _ = http;
        var feed = new UsgsVolcanoFeed(http, store, new RecordingLog());
        Assert.Equal("USGS volcanoes", feed.Name);
        Assert.Equal(TimeSpan.FromMinutes(30), feed.Interval);
        Assert.Equal(FeedRunResult.Ok, await feed.RunOnceAsync(CancellationToken.None));
        var v = store.At(Now, live: true);
        Assert.Equal(AlertsState.Current, v.AlertsState);
        Assert.Equal(3, v.Alerts.Count);
    }

    [Fact]
    public async Task AFailedFetchIsRecordedAndThrown()
    {
        var (store, http) = Make(new SampleHttpHandler());   // every URL answers 404
        using var _ = http;
        store.AddAlerts([]);   // an earlier good check, so a failure now reads as Stale
        await Assert.ThrowsAsync<HttpRequestException>(() => new WeeklyReportFeed(http, store, new RecordingLog()).RunOnceAsync(CancellationToken.None));
        Assert.True(store.At(Now, live: true).ReportCheckFailing);
        await Assert.ThrowsAsync<HttpRequestException>(() => new UsgsVolcanoFeed(http, store, new RecordingLog()).RunOnceAsync(CancellationToken.None));
        Assert.Equal(AlertsState.Stale, store.At(Now, live: true).AlertsState);
    }

    [Fact]
    public async Task AnHtmlPageIsAFailure()
    {
        var handler = new SampleHttpHandler();
        handler.MapText(ReportUrl, "<html><body>Service unavailable</body></html>");
        handler.MapText(AlertsUrl, "<html><body>Service unavailable</body></html>");
        var (store, http) = Make(handler);
        using var _ = http;
        store.AddAlerts([]);
        await Assert.ThrowsAnyAsync<Exception>(() => new WeeklyReportFeed(http, store, new RecordingLog()).RunOnceAsync(CancellationToken.None));
        await Assert.ThrowsAnyAsync<Exception>(() => new UsgsVolcanoFeed(http, store, new RecordingLog()).RunOnceAsync(CancellationToken.None));
        var v = store.At(Now, live: true);
        Assert.True(v.ReportCheckFailing);
        Assert.Equal(AlertsState.Stale, v.AlertsState);
    }

    [Fact]
    public async Task AShutdownIsNotAFailure()
    {
        var handler = new SampleHttpHandler();
        handler.Map(ReportUrl, Sample("gvp_weekly_rss.xml"));
        var (store, http) = Make(handler);
        using var _ = http;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WeeklyReportFeed(http, store, new RecordingLog()).RunOnceAsync(cts.Token));
        Assert.False(store.At(Now, live: true).ReportCheckFailing);
    }
}
