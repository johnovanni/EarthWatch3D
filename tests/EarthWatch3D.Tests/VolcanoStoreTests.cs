using System.IO;
using System.Text;
using AstroCore.Earth;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Volcanoes;

namespace EarthWatch3D.Tests;

public sealed class VolcanoStoreTests : IDisposable
{
    private const int GreatSitkin = 311120, Kilauea = 332010, Ahyi = 284141;
    private static readonly DateTime T0 = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew3d-volc-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);

    private static WeeklyReport SampleReport(RecordingLog? log = null)
    {
        using var s = File.OpenRead(Sample("gvp_weekly_rss.xml"));
        return WeeklyReportReader.Read(s, log ?? new RecordingLog())!;
    }

    private static IReadOnlyList<UsgsAlert> SampleAlerts()
    {
        using var s = File.OpenRead(Sample("usgs_volcano_elevated.json"));
        return UsgsVolcanoReader.Read(s, new RecordingLog());
    }

    private static UsgsAlert Alert(int vnum, string name, DateTime? sent = null, string level = "WATCH", string color = "ORANGE") =>
        new(vnum, name, level, color, sent ?? T0, null);

    private static WeeklyItem Item(int vnum, string name = "X", string country = "Nowhere", GeoPosition? pos = null) =>
        new(vnum, name, country, EruptionKind.New, "T", "S", pos);

    private static WeeklyReport Report(DateTime published, params WeeklyItem[] items) =>
        new(DateOnly.FromDateTime(published).AddDays(-6), DateOnly.FromDateTime(published), published, items);

    private (VolcanoStore Store, TestClock Clock, RecordingLog Log) Make(string? file = null, DateTime? now = null)
    {
        var clock = new TestClock(now ?? T0);
        var log = new RecordingLog();
        return (new VolcanoStore(clock, VolcanoList.Bundled, file, log), clock, log);
    }

    [Fact]
    public void LiveShowsTheNewestReportAndTheAlerts()
    {
        var (store, _, _) = Make();
        store.AddReport(SampleReport());
        store.AddAlerts(SampleAlerts());
        var v = store.At(T0, live: true);
        Assert.Equal(24, v.Markers.Count);
        Assert.Equal(AlertsState.Current, v.AlertsState);
        Assert.Equal(3, v.Alerts.Count);
        Assert.NotNull(v.Week);
        Assert.NotNull(v.Markers.Single(m => m.Vnum == GreatSitkin).Alert);
        Assert.NotNull(v.Markers.Single(m => m.Vnum == Kilauea).Alert);
        var ahyi = v.Markers.Single(m => m.Vnum == Ahyi);
        Assert.Null(ahyi.Report);
        Assert.NotNull(ahyi.Alert);
        Assert.Equal(1, v.Markers.Count(m => m.Report is null));
        Assert.All(v.Markers, m => Assert.Equal(EventSource.Volcano, m.Source));
        Assert.Equal(T0, v.ReportCheckedUtc);
        Assert.Equal(T0, v.AlertsCheckedUtc);
    }

    [Fact]
    public void NamesFollowTheSources()
    {
        var (store, _, _) = Make();
        store.AddReport(SampleReport());
        store.AddAlerts(SampleAlerts());
        var v = store.At(T0, live: true);
        var ahyi = v.Markers.Single(m => m.Vnum == Ahyi);
        Assert.Equal("Ahyi Seamount", ahyi.Title);
        Assert.Equal("vn284141", ahyi.Id);
        Assert.Equal("https://volcano.si.edu/volcano.cfm?vn=284141", ahyi.Link!.AbsoluteUri);
        Assert.Equal(ahyi.Alert!.NoticeSentUtc, ahyi.TimeUtc);
        var sitkin = v.Markers.Single(m => m.Vnum == GreatSitkin);
        Assert.Equal("Great Sitkin", sitkin.Title);
        Assert.Equal("United States", sitkin.Country);
        Assert.Equal(v.Week!.PublishedUtc, sitkin.TimeUtc);

        // The report's name wins over the USGS one; USGS wins over the list.
        var (s2, _, _) = Make();
        s2.AddReport(Report(T0, Item(GreatSitkin, "Report Name", "Elsewhere")));
        s2.AddAlerts([Alert(GreatSitkin, "Usgs Name"), Alert(Ahyi, "Usgs Ahyi")]);
        var v2 = s2.At(T0, true);
        Assert.Equal("Report Name", v2.Markers.Single(m => m.Vnum == GreatSitkin).Title);
        Assert.Equal("United States", v2.Markers.Single(m => m.Vnum == GreatSitkin).Country);
        Assert.Equal("Usgs Ahyi", v2.Markers.Single(m => m.Vnum == Ahyi).Title);
    }

    [Fact]
    public void OneMarkerPerVolcano()
    {
        var (store, _, _) = Make();
        store.AddReport(Report(T0, Item(GreatSitkin, "A", pos: new GeoPosition(1, 1)), Item(GreatSitkin, "B", pos: new GeoPosition(2, 2))));
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        var v = store.At(T0, true);
        var m = Assert.Single(v.Markers);
        Assert.Equal(VolcanoList.Bundled.Find(GreatSitkin)!.Position, m.Location);
        Assert.NotNull(m.Alert);
    }

    [Fact]
    public void APositionFromTheReportOnlyWhenTheListHasNone()
    {
        var (store, _, log) = Make();
        Assert.Null(VolcanoList.Bundled.Find(999999991));
        store.AddReport(Report(T0, Item(999999991, "Fresh", "Somewhere", new GeoPosition(10, 20)), Item(999999992, "Lost")));
        var v = store.At(T0, true);
        var m = Assert.Single(v.Markers);
        Assert.Equal(new GeoPosition(10, 20), m.Location);
        Assert.Equal("Somewhere", m.Country);
        Assert.Contains(log.Warnings, w => w.Contains("999999992"));
    }

    [Fact]
    public void AnAlertWhoseVolcanoIsUnknownIsLoggedAndNotDrawn()
    {
        var (store, _, log) = Make();
        store.AddAlerts([Alert(999999993, "Mystery")]);
        var v = store.At(T0, true);
        Assert.Empty(v.Markers);
        Assert.Single(v.Alerts);
        Assert.Contains(log.Warnings, w => w.Contains("999999993"));
    }

    [Fact]
    public void ReplayShowsTheReportInForce()
    {
        var (store, clock, _) = Make(now: new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc));
        store.AddReport(Report(new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc), Item(GreatSitkin)));
        clock.UtcNow = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        store.AddReport(Report(clock.UtcNow, Item(Kilauea)));

        var v5 = store.At(new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), live: false);
        Assert.Equal(new DateOnly(2026, 12, 2), v5.Week!.To);
        Assert.Equal(GreatSitkin, Assert.Single(v5.Markers).Vnum);
        Assert.False(v5.NoReportBefore);

        var v1 = store.At(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), live: false);
        Assert.True(v1.NoReportBefore);
        Assert.Null(v1.Week);
        Assert.Empty(v1.Markers);
    }

    [Fact]
    public void ReplayShowsTheAlertsInForce()
    {
        var (store, clock, _) = Make(now: T0);
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        clock.UtcNow = T0.AddHours(2);
        store.AddAlerts([]);

        var at11 = store.At(T0.AddHours(1), live: false);
        Assert.Single(at11.Alerts);
        Assert.Equal(AlertsState.Current, at11.AlertsState);
        Assert.Single(at11.Markers);

        var at13 = store.At(T0.AddHours(3), live: false);
        Assert.Empty(at13.Alerts);
        Assert.Equal(AlertsState.Current, at13.AlertsState);

        var at09 = store.At(T0.AddHours(-1), live: false);
        Assert.Empty(at09.Alerts);
        Assert.Equal(AlertsState.NoneSavedBefore, at09.AlertsState);
    }

    [Fact]
    public void AFailingCheckIsSaidEvenBeforeTheFirstSuccessAndNotInReplay()
    {
        var (store, _, _) = Make();
        Assert.False(store.At(T0, true).AlertsCheckFailing);
        store.AlertsCheckFailed();
        var before = store.At(T0, true);
        Assert.Equal(AlertsState.NotYetChecked, before.AlertsState);
        Assert.True(before.AlertsCheckFailing);
        Assert.False(store.At(T0, false).AlertsCheckFailing);
        store.AddAlerts([]);
        Assert.False(store.At(T0, true).AlertsCheckFailing);
    }

    [Fact]
    public void AnEmptyCheckIsNotNeverChecked()
    {
        var (store, _, _) = Make();
        Assert.Equal(AlertsState.NotYetChecked, store.At(T0, true).AlertsState);
        Assert.Null(store.At(T0, true).AlertsCheckedUtc);
        store.AddAlerts([]);
        var v = store.At(T0, true);
        Assert.Equal(AlertsState.Current, v.AlertsState);
        Assert.Empty(v.Alerts);
        Assert.Equal(T0, v.AlertsCheckedUtc);
    }

    [Fact]
    public void FailingChecksAreStatedAndOldAlertsGoAfter24Hours()
    {
        var (store, clock, _) = Make();
        store.AddReport(SampleReport());
        store.AddAlerts(SampleAlerts());
        clock.UtcNow = T0.AddHours(1);
        store.AlertsCheckFailed();
        var stale = store.At(clock.UtcNow, true);
        Assert.Equal(AlertsState.Stale, stale.AlertsState);
        Assert.Equal(3, stale.Alerts.Count);
        Assert.Equal(T0, stale.AlertsCheckedUtc);

        clock.UtcNow = T0.AddHours(24).AddMinutes(1);
        var unknown = store.At(clock.UtcNow, true);
        Assert.Equal(AlertsState.Unknown, unknown.AlertsState);
        Assert.Empty(unknown.Alerts);
        Assert.Equal(23, unknown.Markers.Count);
        Assert.All(unknown.Markers, m => Assert.Null(m.Alert));

        // In replay the snapshot in force is Current within the hour after its last successful check; later, not checked then.
        Assert.Equal(AlertsState.Current, store.At(T0.AddMinutes(30), live: false).AlertsState);
        Assert.Equal(AlertsState.NotCheckedThen, store.At(T0.AddHours(2), live: false).AlertsState);
    }

    [Fact]
    public void UnknownAlsoAfterALongGapWithoutAFailureNoted()
    {
        var (store, clock, _) = Make();
        store.AddAlerts(SampleAlerts());
        clock.UtcNow = T0.AddDays(3);
        Assert.Equal(AlertsState.Unknown, store.At(clock.UtcNow, true).AlertsState);
    }

    [Fact]
    public void ReportCheckFailingUntilTheNextReport()
    {
        var (store, clock, _) = Make();
        store.AddReport(Report(T0, Item(GreatSitkin)));
        clock.UtcNow = T0.AddHours(1);
        store.ReportCheckFailed();
        var v = store.At(clock.UtcNow, true);
        Assert.True(v.ReportCheckFailing);
        Assert.Equal(T0, v.ReportCheckedUtc);
        Assert.Single(v.Markers);
        store.AddReport(Report(T0, Item(GreatSitkin)));
        Assert.False(store.At(clock.UtcNow, true).ReportCheckFailing);
        Assert.Equal(clock.UtcNow, store.At(clock.UtcNow, true).ReportCheckedUtc);
    }

    [Fact]
    public void AddingTheSameWeekAgainReplacesIt()
    {
        var (store, _, _) = Make();
        store.AddReport(Report(T0, Item(GreatSitkin)));
        store.AddReport(Report(T0, Item(Kilauea)));
        Assert.Equal(Kilauea, Assert.Single(store.At(T0, true).Markers).Vnum);
    }

    [Fact]
    public void AnEmptyReportDoesNotReplaceTheSavedOne()
    {
        var (store, clock, log) = Make();
        store.AddReport(Report(T0, Item(GreatSitkin)));
        clock.UtcNow = T0.AddHours(5);
        store.AddReport(Report(T0.AddDays(7)));
        var v = store.At(clock.UtcNow, true);
        Assert.Single(v.Markers);
        Assert.Equal(1, store.ReportCount);
        Assert.Equal(T0, v.ReportCheckedUtc);
        Assert.NotEmpty(log.Warnings);
    }

    [Fact]
    public void AlertsSnapshotOnlyWhenTheyDiffer()
    {
        var (store, clock, _) = Make();
        store.AddAlerts(SampleAlerts());
        clock.UtcNow = T0.AddHours(1);
        store.AddAlerts(SampleAlerts());
        Assert.Equal(T0.AddHours(1), store.At(clock.UtcNow, true).AlertsCheckedUtc);
        // Only one snapshot, so replay before the second check still sees the first, and nothing is saved twice.
        Assert.Equal(3, store.At(T0.AddMinutes(30), false).Alerts.Count);
        Assert.Equal(1, store.SnapshotCount);
    }

    [Fact]
    public void SavedAndLoadedAgain()
    {
        var file = Path.Combine(_dir, "volcanoes.json");
        var (a, _, _) = Make(file);
        a.AddReport(SampleReport());
        a.AddAlerts(SampleAlerts());
        var (b, _, log) = Make(file);
        b.Load();
        var va = a.At(T0, true);
        var vb = b.At(T0, true);
        Assert.Empty(log.Warnings);
        Assert.Equal(va.Markers.Select(m => (m.Id, m.Title, m.Country, m.Location, m.TimeUtc, m.Alert)),
                     vb.Markers.Select(m => (m.Id, m.Title, m.Country, m.Location, m.TimeUtc, m.Alert)));
        Assert.Equal(va.Week!.Items.Count, vb.Week!.Items.Count);
        Assert.Equal(va.Week.PublishedUtc, vb.Week.PublishedUtc);
        Assert.Equal(va.Alerts, vb.Alerts);
        Assert.Equal(va.AlertsCheckedUtc, vb.AlertsCheckedUtc);
        Assert.Equal(va.ReportCheckedUtc, vb.ReportCheckedUtc);
        Assert.Equal(va.Markers.Select(m => m.Report?.Summary), vb.Markers.Select(m => m.Report?.Summary));
    }

    [Fact]
    public void DamagedFileStartsEmpty()
    {
        var file = Path.Combine(_dir, "volcanoes.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(file, "{not json");
        var (store, _, log) = Make(file);
        store.Load();
        var v = store.At(T0, true);
        Assert.Empty(v.Markers);
        Assert.Equal(AlertsState.NotYetChecked, v.AlertsState);
        Assert.Single(log.Warnings);
        store.AddAlerts([]);   // and it still works afterwards
        Assert.Equal(AlertsState.Current, store.At(T0, true).AlertsState);
    }

    [Theory]
    [InlineData("{\"Version\":1,\"Reports\":[null],\"Snapshots\":[]}")]
    [InlineData("{\"Version\":1,\"Reports\":[{\"From\":\"2026-11-26\",\"To\":\"2026-12-02\",\"PublishedUtc\":\"2026-12-02T12:00:00Z\",\"Items\":null}],\"Snapshots\":[]}")]
    [InlineData("{\"Version\":1,\"Reports\":[],\"Snapshots\":[{\"AtUtc\":\"2026-12-02T12:00:00Z\",\"Alerts\":null}]}")]
    [InlineData("{\"Version\":1,\"Reports\":[],\"Snapshots\":[null]}")]
    [InlineData("{\"Version\":1,\"Reports\":[],\"Snapshots\":[{\"AtUtc\":\"2026-12-02T12:00:00Z\",\"Alerts\":[null]}]}")]
    public void ValidJsonWithNullsStartsEmpty(string json)
    {
        var file = Path.Combine(_dir, "volcanoes.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(file, json);
        var (store, _, log) = Make(file);
        store.Load();
        var v = store.At(T0, true);
        Assert.Empty(v.Markers);
        Assert.Empty(v.Alerts);
        Assert.Single(log.Warnings);
    }

    [Fact]
    public void LiveShowsTheNewestEvenWhenTheDisplayTimeIsEarlier()
    {
        var (store, _, _) = Make();
        store.AddReport(Report(T0.AddHours(1), Item(GreatSitkin)));   // published after the display time (clock skew)
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);          // saved at T0, display time is earlier
        var v = store.At(T0.AddMinutes(-5), live: true);
        Assert.False(v.NoReportBefore);
        Assert.Single(v.Alerts);
        Assert.Equal(AlertsState.Current, v.AlertsState);
        Assert.NotNull(Assert.Single(v.Markers).Alert);
        Assert.True(store.At(T0.AddMinutes(-5), live: false).NoReportBefore);
    }

    [Fact]
    public void OldDataIsDropped()
    {
        var (store, clock, _) = Make();
        store.AddReport(Report(T0, Item(GreatSitkin)));
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);            // snapshot 1 at T0
        clock.UtcNow = T0.AddDays(1);
        store.AddAlerts([]);                                               // snapshot 2
        clock.UtcNow = T0.AddDays(10);
        store.AddAlerts([Alert(Kilauea, "Kilauea")]);                      // snapshot 3; 1 is older than 8 d, 2 is the baseline
        Assert.Equal(2, store.SnapshotCount);
        Assert.Empty(store.At(T0.AddDays(5), false).Alerts);               // the baseline still answers
        Assert.Equal(AlertsState.NoneSavedBefore, store.At(T0.AddHours(12), false).AlertsState);
        clock.UtcNow = T0.AddDays(57);
        store.AddReport(Report(T0.AddDays(56), Item(Kilauea)));
        Assert.Equal(1, store.ReportCount);
        Assert.True(store.At(T0.AddDays(1), false).NoReportBefore);
    }

    [Fact]
    public void ChangedIsRaisedAfterEveryChange()
    {
        var (store, _, _) = Make();
        var n = 0;
        store.Changed += (_, _) => n++;
        store.AddReport(Report(T0, Item(GreatSitkin)));
        store.AddAlerts([]);
        store.ReportCheckFailed();
        store.AlertsCheckFailed();
        Assert.Equal(4, n);
    }

    private static WeeklyReport Week(DateOnly from, DateOnly to, DateTime published, params WeeklyItem[] items) => new(from, to, published, items);

    [Fact]
    public void TheNewestReportIsKeptHoweverOld()
    {
        // The feed can serve the same old week for months: it must stay shown, not turn into "Loading volcano reports…".
        var (store, clock, _) = Make();
        store.AddReport(Report(T0.AddDays(-7), Item(Kilauea)));
        store.AddReport(Report(T0, Item(GreatSitkin)));
        clock.UtcNow = T0.AddDays(60);
        store.AddReport(Report(T0, Item(GreatSitkin)));   // the same week again, 60 days later
        Assert.Equal(1, store.ReportCount);                // the older week is dropped, the newest kept
        var v = store.At(clock.UtcNow, live: true);
        Assert.NotNull(v.Week);
        Assert.Equal(GreatSitkin, Assert.Single(v.Markers).Vnum);
        Assert.Equal(GreatSitkin, Assert.Single(store.At(clock.UtcNow, live: false).Markers).Vnum);
    }

    [Fact]
    public void AnOlderWeekSentAgainDoesNotReplaceANewerOne()
    {
        var (store, clock, _) = Make();
        var dec9 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        store.AddReport(Week(new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 9), dec9, Item(Kilauea)));
        clock.UtcNow = dec9.AddDays(1);
        // The week before, re-sent with a newer publication time.
        store.AddReport(Week(new DateOnly(2026, 11, 26), new DateOnly(2026, 12, 2), dec9.AddDays(1), Item(GreatSitkin)));
        Assert.Equal(new DateOnly(2026, 12, 9), store.At(clock.UtcNow, live: true).Week!.To);
        Assert.Equal(new DateOnly(2026, 12, 9), store.At(clock.UtcNow, live: false).Week!.To);
        Assert.Equal(new DateOnly(2026, 12, 9), store.At(dec9.AddHours(1), live: false).Week!.To);
    }

    [Fact]
    public void AlertsConfirmedWithinTheHourAreCurrentInReplay()
    {
        var (store, clock, _) = Make();
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        for (int i = 1; i <= 6; i++)
        {
            clock.UtcNow = T0.AddMinutes(30 * i);
            store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);   // the same alerts every 30 minutes, to T0 + 3 h
        }
        Assert.Equal(1, store.SnapshotCount);
        foreach (var at in new[] { T0.AddMinutes(10), T0.AddHours(2), T0.AddHours(3.5), T0.AddHours(4) })
        {
            var v = store.At(at, live: false);
            Assert.Equal(AlertsState.Current, v.AlertsState);
            Assert.Single(v.Alerts);
        }
        var after = store.At(T0.AddHours(4).AddMinutes(1), live: false);   // over an hour after the last check
        Assert.Equal(AlertsState.NotCheckedThen, after.AlertsState);
        Assert.Empty(after.Alerts);
        Assert.Empty(after.Markers);   // the alert-only marker goes too
    }

    [Fact]
    public void AGapInTheChecksIsNotCheckedThenInReplay()
    {
        // The app was closed from T0 + 30 min to T0 + 5 h; the alerts were the same before and after.
        var (store, clock, _) = Make();
        store.AddReport(Report(T0, Item(GreatSitkin, "Great Sitkin", "United States")));
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        clock.UtcNow = T0.AddMinutes(30);
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        clock.UtcNow = T0.AddHours(5);
        store.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);

        Assert.Equal(AlertsState.Current, store.At(T0.AddHours(1), live: false).AlertsState);
        var gap = store.At(T0.AddHours(3), live: false);
        Assert.Equal(AlertsState.NotCheckedThen, gap.AlertsState);
        Assert.Empty(gap.Alerts);
        Assert.Null(Assert.Single(gap.Markers).Alert);   // the report's marker stays, without a ring
        var back = store.At(T0.AddHours(5).AddMinutes(1), live: false);
        Assert.Equal(AlertsState.Current, back.AlertsState);
        Assert.NotNull(Assert.Single(back.Markers).Alert);
        // Live is not affected.
        Assert.Equal(AlertsState.Current, store.At(clock.UtcNow, live: true).AlertsState);
    }

    [Fact]
    public void TheConfirmationsAreSavedAndLoaded()
    {
        var file = Path.Combine(_dir, "volcanoes.json");
        var (a, clock, _) = Make(file);
        a.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        clock.UtcNow = T0.AddHours(1);
        a.AddAlerts([Alert(GreatSitkin, "Great Sitkin")]);
        var (b, _, log) = Make(file, now: T0.AddHours(1));
        b.Load();
        Assert.Empty(log.Warnings);
        Assert.Equal(AlertsState.Current, b.At(T0.AddHours(1.5), live: false).AlertsState);
        Assert.Equal(AlertsState.NotCheckedThen, b.At(T0.AddHours(2.5), live: false).AlertsState);
    }

    [Fact]
    public void AFileWithoutConfirmationsLoadsAndCountsFromTheSnapshotTime()
    {
        // Written before snapshots had ConfirmedUtc.
        var file = Path.Combine(_dir, "volcanoes.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(file, """
            {"Version":1,"ReportCheckedUtc":null,"AlertsCheckedUtc":"2026-12-03T10:00:00Z","Reports":[],
             "Snapshots":[{"AtUtc":"2026-12-03T10:00:00Z","Alerts":[{"Vnum":311120,"Name":"Great Sitkin","AlertLevel":"WATCH",
               "ColorCode":"ORANGE","NoticeSentUtc":"2026-12-03T10:00:00Z","NoticeUrl":null}]}]}
            """);
        var (store, _, log) = Make(file, now: T0.AddMinutes(10));
        store.Load();
        Assert.Empty(log.Warnings);
        var live = store.At(T0.AddMinutes(10), live: true);
        Assert.Equal(AlertsState.Current, live.AlertsState);
        Assert.Single(live.Alerts);
        Assert.Equal(AlertsState.Current, store.At(T0.AddMinutes(30), live: false).AlertsState);
        Assert.Single(store.At(T0.AddMinutes(30), live: false).Alerts);
        Assert.Equal(AlertsState.NotCheckedThen, store.At(T0.AddHours(2), live: false).AlertsState);
    }
}
