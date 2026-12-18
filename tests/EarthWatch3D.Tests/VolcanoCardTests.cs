using System.IO;
using System.Windows;
using System.Windows.Controls;
using AstroCore.Earth;
using EarthWatch3D.App;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.App.Views;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Feeds.Nws;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using EarthWatch3D.Core.Storage;
using EarthWatch3D.Core.Volcanoes;
using GlobeCore.Feeds;
using GlobeCore.Regions;
using GlobeCore.Storage;

namespace EarthWatch3D.Tests;

public sealed class VolcanoCardTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 14, 5, 0, DateTimeKind.Utc);

    private sealed record Rig(MainViewModel Vm, VolcanoStore Store, TestClock Clock)
    {
        public IReadOnlyList<string> Lines => Vm.VolcanoCard.Lines;
    }

    private static Rig Make(DateTime? now = null)
    {
        var clock = new TestClock(now ?? Now);
        var store = new VolcanoStore(clock, VolcanoList.Bundled, null, new RecordingLog());
        return new Rig(new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store), store, clock);
    }

    // Covers 26 Nov-2 Dec 2026.
    private static WeeklyReport Report(DateTime? published = null) =>
        new(new DateOnly(2026, 11, 26), new DateOnly(2026, 12, 2), published ?? new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc),
            [new WeeklyItem(311120, "Great Sitkin", "United States", EruptionKind.New, "T", "S", null)]);

    private static UsgsAlert Alert(int vnum, string level) => new(vnum, "V" + vnum, level, "ORANGE", Now, null);

    [Fact]
    public void ANormalWeekGivesTheReportAndTheAlertCounts()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([Alert(1, "ADVISORY"), Alert(2, "WATCH"), Alert(3, "Advisory")]);
        Assert.Equal(["Weekly report for 26 Nov–2 Dec 2026", "Smithsonian / USGS", "US alerts: 1 Watch, 2 Advisory"], r.Lines);
    }

    [Fact]
    public void AllThreeLevelsComeInOrderWarningWatchAdvisory()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([Alert(1, "ADVISORY"), Alert(2, "WARNING"), Alert(3, "WATCH")]);
        Assert.Equal("US alerts: 1 Warning, 1 Watch, 1 Advisory", r.Lines[2]);
    }

    [Fact]
    public void AnUnknownLevelIsCountedAsOtherAndNeverCalledNormal()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([Alert(1, "WATCH"), Alert(2, "UNASSIGNED")]);
        Assert.Equal("US alerts: 1 Watch, 1 other (UNASSIGNED)", r.Lines[2]);

        var only = Make();
        only.Store.AddReport(Report());
        only.Store.AddAlerts([Alert(1, "UNASSIGNED")]);
        Assert.Equal("US alerts: 1 other (UNASSIGNED)", only.Lines[2]);
    }

    [Fact]
    public void NoneAboveNormalIsSaidAsThat()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([]);
        Assert.Equal(["Weekly report for 26 Nov–2 Dec 2026", "Smithsonian / USGS", "No US volcano above normal"], r.Lines);
    }

    [Fact]
    public void AnOldReportSaysNoNewerOneYetWithoutANewFetch()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([]);
        Assert.DoesNotContain(r.Lines, l => l.StartsWith("No newer"));
        r.Clock.UtcNow = new DateTime(2026, 12, 12, 14, 5, 0, DateTimeKind.Utc);   // 10 days after the week's end
        r.Vm.Tick();
        Assert.DoesNotContain(r.Lines, l => l.StartsWith("No newer"));
        r.Clock.UtcNow = new DateTime(2026, 12, 12, 23, 59, 0, DateTimeKind.Utc);
        r.Vm.Tick();
        Assert.DoesNotContain(r.Lines, l => l.StartsWith("No newer"));
        r.Clock.UtcNow = new DateTime(2026, 12, 13, 0, 1, 0, DateTimeKind.Utc);   // 11 days
        r.Vm.Tick();
        Assert.Contains("The Smithsonian's feed has no newer report yet; their website may have one.", r.Lines);
    }

    [Fact]
    public void AFailingReportCheckSaysSinceWhenTheLastSuccessWas()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([]);
        r.Store.ReportCheckFailed();
        Assert.Contains("Could not check for a newer report since 14:05 UTC. Still trying.", r.Lines);
    }

    [Fact]
    public void StaleAlertsSayAsOfAndUnknownSaysSince()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([Alert(2, "WATCH")]);
        r.Clock.UtcNow = Now.AddHours(1);
        r.Store.AlertsCheckFailed();
        Assert.Contains("US alerts as of 14:05 UTC; could not check since. Still trying.", r.Lines);
        Assert.Contains("US alerts: 1 Watch", r.Lines);

        r.Clock.UtcNow = Now.AddHours(25);
        r.Vm.Tick();   // no new fetch: the time alone makes them unknown
        Assert.Contains("US volcano alerts unknown: could not check since 3 Dec 14:05 UTC.", r.Lines);
        Assert.DoesNotContain(r.Lines, l => l.StartsWith("US alerts"));
    }

    [Fact]
    public void AReplayBeforeAnythingWasSavedSaysSo()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([]);
        r.Vm.Timeline.ReplayAt(Now.AddDays(-3));
        Assert.Equal(["No volcano report saved from before this time", "No US alerts saved from before this time"], r.Lines);
    }

    [Fact]
    public void AReplayWhenTheAlertsWereNotCheckedSaysSo()
    {
        var r = Make();
        r.Store.AddReport(Report());
        r.Store.AddAlerts([Alert(2, "WATCH")]);
        r.Clock.UtcNow = Now.AddHours(5);
        r.Store.AddAlerts([Alert(2, "WATCH")]);   // the app was closed in between
        r.Vm.Timeline.ReplayAt(Now.AddHours(3));
        Assert.Equal(["Weekly report for 26 Nov–2 Dec 2026", "Smithsonian / USGS",
                      "US alerts not checked at this time (the app was not running or could not reach USGS)."], r.Lines);
        r.Vm.Timeline.ReplayAt(Now.AddMinutes(30));
        Assert.Contains("US alerts: 1 Watch", r.Lines);
    }

    [Fact]
    public void NothingYetIsLoadingAndFailureIsNotLoadingForever()
    {
        var r = Make();
        Assert.Equal(["Loading volcano reports…"], r.Lines);

        r.Store.AlertsCheckFailed();
        Assert.Equal(["Loading volcano reports…", "Could not check US volcano alerts yet. Still trying."], r.Lines);

        r.Store.ReportCheckFailed();
        Assert.Equal(["Could not get the volcano report yet. Still trying.", "Could not check US volcano alerts yet. Still trying."], r.Lines);
    }

    [Fact]
    public void TheCardLinesFollowTheStoreOnAnyThread()
    {
        var r = Make();
        var thread = new Thread(() => r.Store.AddReport(Report()));
        thread.Start();
        thread.Join();
        Assert.Equal(["Weekly report for 26 Nov–2 Dec 2026", "Smithsonian / USGS"], r.Lines.Take(2));
    }

    [Fact]
    public void TheCardShowsWhileTheLayerIsOnAndNotInClimate()
    {
        var r = Make();
        Assert.False(r.Vm.VolcanoCard.IsShown);
        r.Vm.Layers.ShowVolcanoes = true;
        Assert.True(r.Vm.VolcanoCard.IsShown);
        r.Vm.Layers.ShowTemperature = true;
        r.Vm.Temperature.View = TemperatureView.Climate;
        Assert.False(r.Vm.VolcanoCard.IsShown);
        r.Vm.Temperature.View = TemperatureView.Now;
        Assert.True(r.Vm.VolcanoCard.IsShown);
        r.Vm.Layers.ShowVolcanoes = false;
        Assert.False(r.Vm.VolcanoCard.IsShown);
    }

    [Fact]
    public void TheCardOverlapsNothingInTheDefaultWindow() => Sta.Run(() =>
    {
        var clock = new TestClock(Now);
        var vm = new MainViewModel(clock, new FakeSettingsStore());
        var paths = new AppPaths(new AppDataRoot(Path.Combine(Path.GetTempPath(), "ew3d-vcard-" + Guid.NewGuid().ToString("N"))));
        var zones = new ZoneCache(new FeedHttp(AppInfo.UserAgent, new SampleHttpHandler()), paths, clock, new RecordingLog());
        var window = new MainWindow(vm, new EventStore(clock), zones, new LiveLightningSource(new LightningBuffer(10), () => false),
            new ViewState(), new TaskCompletionSource<CurrentBoundaries>().Task, new RecordingLog());
        var root = (Grid)window.Content;
        var card = (VolcanoCard)root.FindName("VolcanoCard");
        var temperature = (FrameworkElement)root.FindName("TemperatureCard");
        Assert.Contains(card, window.Scene.HoverBlockers);
        Layout();
        Assert.False(Shown(card));

        // Every line at once: the tallest the card gets.
        vm.Volcanoes.AddReport(Report());
        vm.Volcanoes.AddAlerts([Alert(1, "WARNING"), Alert(2, "WATCH"), Alert(3, "ADVISORY")]);
        vm.Volcanoes.ReportCheckFailed();
        vm.Volcanoes.AlertsCheckFailed();
        clock.UtcNow = Now.AddHours(1);
        vm.Tick();
        vm.Layers.ShowVolcanoes = true;
        vm.Layers.ShowTemperature = true;
        vm.Temperature.Map = TemperatureTestMaps.Map(19);
        vm.Temperature.Message = "No temperature map for 19:00 UTC. Still trying.";
        vm.Selection.Select(new WeatherAlert("a1", clock.UtcNow, new GeoPosition(0, 0), "Tornado Warning", null, "Tornado Warning",
            "Extreme", clock.UtcNow, clock.UtcNow.AddHours(1), null, [], [], string.Join(" ", Enumerable.Repeat("Take cover now.", 200))));
        Layout();
        Assert.True(Shown(card) && Shown(temperature));

        var area = Bounds(card);
        Assert.True(area.Width > 300 && area.Height > 40, $"the card is {area}");
        Assert.True(area.Left >= 0 && area.Top >= 0 && area.Bottom <= Bounds((FrameworkElement)root.FindName("Bar")).Top, $"the card is at {area}");
        foreach (var name in new[] { "Strip", "Bar", "Details", "Card", "TemperatureCard" })
        {
            var other = Bounds((FrameworkElement)root.FindName(name));
            Assert.True(other is { Width: > 0, Height: > 0 }, $"{name} is laid out");
            Assert.False(area.IntersectsWith(other), $"the card {area} overlaps {name} {other}");
        }
        Assert.True(area.Bottom <= Bounds(temperature).Top, "above the Temperature card");

        // Alone, it takes the Temperature card's place.
        vm.Layers.ShowTemperature = false;
        Layout();
        Assert.True(Shown(card));
        Assert.Equal(Bounds((FrameworkElement)root.FindName("Bar")).Top - 12, Bounds(card).Bottom, 1);

        vm.Layers.ShowVolcanoes = false;
        Layout();
        Assert.False(Shown(card));

        void Layout()
        {
            for (int i = 0; i < 3; i++)
            {
                root.Measure(new Size(1084, 681));
                root.Arrange(new Rect(0, 0, 1084, 681));
                root.UpdateLayout();
            }
        }
        Rect Bounds(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
        static bool Shown(FrameworkElement e) => e.Visibility == Visibility.Visible && e.ActualHeight > 0;
    });
}
