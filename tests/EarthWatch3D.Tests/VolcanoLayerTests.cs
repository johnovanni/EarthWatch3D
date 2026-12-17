using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using AstroCore.Earth;
using EarthWatch3D.App.Diagnostics;
using EarthWatch3D.App.Layers;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.App.Views;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Storage;
using EarthWatch3D.Core.Volcanoes;
using GlobeCore.Geo;
using GlobeCore.Wpf.Camera;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.Tests;

/// <summary>The Volcanoes layer: its switch, its markers on the overlay, their hover text and their details.</summary>
[Collection(ViewTests.Name)]
public sealed class VolcanoLayerTests
{
    private const int Aira = 282080, GreatSitkin = 311120, Ahyi = 284141, Pelorus = 243018;
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);

    private static WeeklyReport SampleReport()
    {
        using var s = File.OpenRead(Sample("gvp_weekly_rss.xml"));
        return WeeklyReportReader.Read(s, new RecordingLog())!;
    }

    private static IReadOnlyList<UsgsAlert> SampleAlerts()
    {
        using var s = File.OpenRead(Sample("usgs_volcano_elevated.json"));
        return UsgsVolcanoReader.Read(s, new RecordingLog());
    }

    private static VolcanoStore FilledStore(TestClock clock)
    {
        var store = new VolcanoStore(clock, VolcanoList.Bundled, null, new RecordingLog());
        store.AddReport(SampleReport());
        store.AddAlerts(SampleAlerts());
        return store;
    }

    private static IReadOnlyList<VolcanoMarker> SampleMarkers() => FilledStore(new TestClock(Now)).At(Now, live: true).Markers;

    private static VolcanoMarker Marker(int vnum) => SampleMarkers().Single(m => m.Vnum == vnum);

    private static string Hover(VolcanoMarker m) => SelectionViewModel.HoverText(m, Now, DistanceUnits.Kilometres);

    /// <summary>A view model whose volcano record holds the 2026-12-17 samples (or nothing), live at <see cref="Now"/>.</summary>
    private static MainViewModel NewVm(bool filled = true)
    {
        var clock = new TestClock(Now);
        var store = filled ? FilledStore(clock) : new VolcanoStore(clock, VolcanoList.Bundled, null, new RecordingLog());
        return new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store);
    }

    private static Canvas NewCanvas()
    {
        var canvas = new Canvas();
        canvas.Measure(new Size(800, 600));
        canvas.Arrange(new Rect(0, 0, 800, 600));
        return canvas;
    }

    /// <summary>The camera 4 Earth radii from the center (the whole globe on screen), looking straight down on <paramref name="p"/>.</summary>
    private static Projector Over(GeoPosition p)
    {
        var (pos, look, up) = CameraRules.LookDownOn(p, 4);
        return new Projector(new PerspectiveCamera(pos, look, up, 45), 800, 600);
    }

    private static readonly GeoPosition Tonga = new(-20, -178);

    private static Point ScreenOf(Projector projector, GeoPosition p)
    {
        var u = p.ToUnitVector();
        Assert.True(projector.TryProject(new Point3D(u.X, u.Y, u.Z), out var s));
        return s;
    }

    private static bool FacesCamera(Projector projector, GeoPosition p)
    {
        var u = p.ToUnitVector();
        var eye = projector.Eye;
        return eye.X * u.X + eye.Y * u.Y + eye.Z * u.Z > 1;
    }

    private static List<Canvas> DrawnMarks(Canvas canvas) =>
        [.. canvas.Children.OfType<Canvas>().Where(c => c.Visibility == Visibility.Visible)];

    private static List<string> ShownLabels(Canvas canvas) =>
        [.. canvas.Children.OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text)];

    // ---------------------------------------------------------------- words

    [Fact]
    public void HoverTextNamesTheReportWeek()
    {
        Assert.Equal("Aira, Japan · Continuing eruptive activity · report for 26 Nov–2 Dec 2026", Hover(Marker(Aira)));
        Assert.Equal("Pelorus Reef, Tonga · New eruptive activity · report for 26 Nov–2 Dec 2026", Hover(Marker(Pelorus)));
        Assert.Equal("Great Sitkin, United States · Continuing eruptive activity · report for 26 Nov–2 Dec 2026"
                     + " · USGS: WATCH / ORANGE (notice sent 11 Dec 2026)", Hover(Marker(GreatSitkin)));
        Assert.EndsWith(" · USGS: WATCH / ORANGE (notice sent 11 Dec 2026)", Hover(Marker(GreatSitkin)));
        Assert.Equal("Ahyi Seamount, United States · USGS: ADVISORY / YELLOW (notice sent 11 Dec 2026)", Hover(Marker(Ahyi)));
    }

    [Fact]
    public void DetailsHaveTheSummaryAndBothLinks()
    {
        var vm = new SelectionViewModel(() => Now);
        var aira = Marker(Aira);
        vm.Select(aira);
        Assert.True(vm.IsOpen);
        Assert.Equal("Aira", vm.Title);
        Assert.Equal(
        [
            ("Country", "Japan"),
            ("Report title", "Aira (Japan) - Report for 26 November-2 December 2026 - Continuing Eruptive Activity"),
            ("Activity", "Continuing eruptive activity"),
            ("Report", "26 Nov–2 Dec 2026"),
            ("Source", "Smithsonian / USGS Weekly Volcanic Activity Report"),
        ], vm.Lines);
        Assert.Equal(aira.Report!.Summary, vm.Description);
        Assert.Contains("Caldera?s", vm.Description);   // as sent, the feed's own "?" kept
        Assert.Contains("\n\n", vm.Description);        // paragraphs kept
        Assert.StartsWith("Source: ", vm.Description.Split("\n\n")[^1]);
        Assert.Equal("https://volcano.si.edu/volcano.cfm?vn=282080", vm.Link!.AbsoluteUri);
        Assert.Null(vm.MoreLink);
        Assert.Equal("USGS notice", vm.MoreLinkText);
        Assert.Equal("Smithsonian page", vm.LinkText);

        var sitkin = Marker(GreatSitkin);
        vm.Select(sitkin);
        Assert.Equal(
        [
            ("Country", "United States"),
            ("Report title", "Great Sitkin (United States) - Report for 26 November-2 December 2026 - Continuing Eruptive Activity"),
            ("Activity", "Continuing eruptive activity"),
            ("Report", "26 Nov–2 Dec 2026"),
            ("Source", "Smithsonian / USGS Weekly Volcanic Activity Report"),
            ("USGS", "WATCH / ORANGE, notice sent 11 Dec 2026 20:56 UTC"),
        ], vm.Lines);
        Assert.Equal(sitkin.Report!.Summary, vm.Description);
        Assert.Equal("https://volcano.si.edu/volcano.cfm?vn=311120", vm.Link!.AbsoluteUri);
        Assert.Equal(sitkin.Alert!.NoticeUrl, vm.MoreLink);
        Assert.StartsWith("https://volcanoes.usgs.gov/hans-public/notice/", vm.MoreLink!.AbsoluteUri);

        // Alert only: no report text, the USGS as the source.
        vm.Select(Marker(Ahyi));
        Assert.Equal("Ahyi Seamount", vm.Title);
        Assert.Equal(
        [
            ("Country", "United States"),
            ("USGS", "ADVISORY / YELLOW, notice sent 11 Dec 2026 00:21 UTC"),
            ("Source", "USGS Volcano Hazards Program"),
        ], vm.Lines);
        Assert.Equal("", vm.Description);
        Assert.NotNull(vm.MoreLink);

        // Another event afterwards has no second link.
        vm.Select(new Earthquake("q1", Now, new GeoPosition(0, 0), "M5", new Uri("https://example.org/q"), 5, 10, "", Now));
        Assert.Null(vm.MoreLink);
        Assert.Equal("Source page", vm.LinkText);
        vm.Select(null);
        Assert.Null(vm.MoreLink);
    }

    [Theory]
    [InlineData("2026-11-26", "2026-12-02", "26 Nov–2 Dec 2026")]
    [InlineData("2026-12-03", "2026-12-09", "3–9 Dec 2026")]
    [InlineData("2026-12-29", "2027-01-04", "29 Dec 2026–4 Jan 2027")]
    [InlineData("2026-09-02", "2026-09-08", "2–8 Sep 2026")]
    public void ReportDatesInWords(string from, string to, string expected) =>
        Assert.Equal(expected, VolcanoText.ReportDates(DateOnly.Parse(from), DateOnly.Parse(to)));

    [Fact]
    public void ReportDatesDoNotFollowThePcCulture()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            Assert.Equal("26 Nov–2 Dec 2026", VolcanoText.ReportDates(new DateOnly(2026, 11, 26), new DateOnly(2026, 12, 2)));
            Assert.Equal("Aira, Japan · Continuing eruptive activity · report for 26 Nov–2 Dec 2026", Hover(Marker(Aira)));
        }
        finally { Thread.CurrentThread.CurrentCulture = before; }
    }

    [Fact]
    public void StaleAlertsSayWhenTheyWereLastChecked() => Sta.Run(() =>
    {
        var clock = new TestClock(Now);
        var store = FilledStore(clock);
        var vm = new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store);
        var canvas = NewCanvas();
        var layer = new VolcanoOverlayLayer(vm, canvas, Dispatcher.CurrentDispatcher);
        clock.UtcNow = Now.AddHours(3);
        store.AlertsCheckFailed();
        layer.Refresh();
        var projector = Over(new GeoPosition(52, -176));
        var hit = layer.HitTest(ScreenOf(projector, Marker(GreatSitkin).Location), projector, hover: true);
        Assert.NotNull(hit);
        Assert.EndsWith(" · USGS: WATCH / ORANGE (notice sent 11 Dec 2026) · US alerts as of 12:00 UTC; could not check since", hit!.Tooltip);

        // A volcano abroad has no US alert to doubt.
        var japan = Over(new GeoPosition(31, 131));
        Assert.Equal(Hover(Marker(Aira)), layer.HitTest(ScreenOf(japan, Marker(Aira).Location), japan, hover: true)!.Tooltip);
    });

    [Fact]
    public void AUsVolcanoWithoutARingIsAsStaleAsOneWithIt() => Sta.Run(() =>
    {
        // The last good check listed Kilauea and Ahyi only: Great Sitkin, in the report, has no ring. Then the checks fail.
        var clock = new TestClock(Now);
        var store = new VolcanoStore(clock, VolcanoList.Bundled, null, new RecordingLog());
        store.AddReport(SampleReport());
        store.AddAlerts(SampleAlerts().Where(a => a.Vnum != GreatSitkin).ToList());
        var vm = new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store);
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        var projector = Over(new GeoPosition(52, -176));
        var sitkin = layer.View.Markers.Single(m => m.Vnum == GreatSitkin);
        Assert.Null(sitkin.Alert);
        string Tip() => layer.HitTest(ScreenOf(projector, sitkin.Location), projector, hover: true)!.Tooltip;
        Assert.Equal("Great Sitkin, United States · Continuing eruptive activity · report for 26 Nov–2 Dec 2026", Tip());

        clock.UtcNow = Now.AddHours(3);
        store.AlertsCheckFailed();
        layer.Refresh();
        Assert.Equal("Great Sitkin, United States · Continuing eruptive activity · report for 26 Nov–2 Dec 2026"
                     + " · US alerts as of 12:00 UTC; could not check since", Tip());
    });

    [Fact]
    public void AUsVolcanoSaysWhenItsAlertIsUnknownOrNotCheckedYet() => Sta.Run(() =>
    {
        const string sitkinBase = "Great Sitkin, United States · Continuing eruptive activity · report for 26 Nov–2 Dec 2026";
        var clock = new TestClock(Now);
        var store = new VolcanoStore(clock, VolcanoList.Bundled, null, new RecordingLog());
        store.AddReport(SampleReport());
        var vm = new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store);
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        var alaska = Over(new GeoPosition(52, -176));
        var japan = Over(new GeoPosition(31, 131));
        string Tip(Projector p, int vnum)
        {
            var m = layer.View.Markers.Single(x => x.Vnum == vnum);
            return layer.HitTest(ScreenOf(p, m.Location), p, hover: true)!.Tooltip;
        }

        // Never checked: a US volcano says so; one abroad has no US alert to speak of.
        Assert.Equal(AlertsState.NotYetChecked, layer.View.AlertsState);
        Assert.Equal(sitkinBase + " · US alerts not checked yet", Tip(alaska, GreatSitkin));
        Assert.Equal(Hover(Marker(Aira)), Tip(japan, Aira));

        // Checked, then nothing for over 24 hours: unknown, with when it was last checked.
        store.AddAlerts(SampleAlerts());
        clock.UtcNow = Now.AddHours(25);
        layer.Refresh();
        Assert.Equal(AlertsState.Unknown, layer.View.AlertsState);
        Assert.Equal(sitkinBase + " · US alert unknown: could not check since 17 Dec 12:00 UTC", Tip(alaska, GreatSitkin));
        Assert.Equal(Hover(Marker(Aira)), Tip(japan, Aira));
    });

    [Fact]
    public void AReplayWhenTheAlertsWereNotCheckedSaysNothingAboutLevels() => Sta.Run(() =>
    {
        var clock = new TestClock(Now);
        var store = FilledStore(clock);
        clock.UtcNow = Now.AddHours(5);
        store.AddAlerts(SampleAlerts());   // the app was closed in between
        var vm = new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store);
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        vm.Timeline.ReplayAt(Now.AddHours(3));
        Assert.Equal(AlertsState.NotCheckedThen, layer.View.AlertsState);
        Assert.Equal(23, layer.View.Markers.Count);   // no alert-only marker
        var alaska = Over(new GeoPosition(52, -176));
        var sitkin = layer.View.Markers.Single(m => m.Vnum == GreatSitkin);
        Assert.Equal("Great Sitkin, United States · Continuing eruptive activity · report for 26 Nov–2 Dec 2026",
            layer.HitTest(ScreenOf(alaska, sitkin.Location), alaska, hover: true)!.Tooltip);
    });

    // ---------------------------------------------------------------- the markers

    [Fact]
    public void MarkerLook()
    {
        var white = VolcanoStyle.Fill;
        var dark = VolcanoStyle.ContinuingInterior;
        Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), white);
        Assert.Equal(Color.FromRgb(0x1A, 0x1A, 0x1A), dark);

        Assert.Equal(new VolcanoLook(white, white, null), VolcanoStyle.LookOf(Marker(Pelorus)));    // new: filled white
        Assert.Equal(new VolcanoLook(white, dark, null), VolcanoStyle.LookOf(Marker(Aira)));        // continuing: white outline
        var yellow = Color.FromRgb(0xFF, 0xD4, 0x00);
        Assert.Equal(new VolcanoLook(yellow, dark, yellow), VolcanoStyle.LookOf(Marker(Ahyi)));    // alert only: alert-color outline and ring
        var sitkin = Marker(GreatSitkin);
        Assert.Equal(new VolcanoLook(white, dark, Color.FromRgb(0xFF, 0x8C, 0x00)), VolcanoStyle.LookOf(sitkin));   // report and alert: ring

        Assert.Equal(Color.FromRgb(0xE0, 0x00, 0x00), VolcanoStyle.RingColor("RED"));
        Assert.Equal(Color.FromRgb(0xFF, 0x8C, 0x00), VolcanoStyle.RingColor("ORANGE"));
        Assert.Equal(Color.FromRgb(0xFF, 0xD4, 0x00), VolcanoStyle.RingColor("YELLOW"));

        // An unknown color code: a gray ring, and the hover says it as sent.
        var purple = sitkin with { Alert = sitkin.Alert! with { ColorCode = "PURPLE" } };
        var gray = Color.FromRgb(0x9A, 0xA0, 0xA6);
        Assert.Equal(gray, VolcanoStyle.RingColor("PURPLE"));
        Assert.Equal(new VolcanoLook(white, dark, gray), VolcanoStyle.LookOf(purple));
        Assert.EndsWith(" · USGS: WATCH / PURPLE (notice sent 11 Dec 2026)", Hover(purple));
        var ahyiPurple = Marker(Ahyi) with { Alert = Marker(Ahyi).Alert! with { ColorCode = "PURPLE" } };
        Assert.Equal(new VolcanoLook(gray, dark, gray), VolcanoStyle.LookOf(ahyiPurple));
    }

    [Fact]
    public void TheMarksAreDrawnInTheirColorsAtOneSizeOnScreen() => Sta.Run(() =>
    {
        var vm = NewVm();
        var canvas = NewCanvas();
        var layer = new VolcanoOverlayLayer(vm, canvas, Dispatcher.CurrentDispatcher);
        foreach (double distance in new[] { 3.0, 1.6 })
        {
            var (pos, look, up) = CameraRules.LookDownOn(new GeoPosition(52, -176), distance);
            var projector = new Projector(new PerspectiveCamera(pos, look, up, 45), 800, 600);
            layer.Render(canvas, projector);
            var s = ScreenOf(projector, Marker(GreatSitkin).Location);
            var mark = DrawnMarks(canvas).Single(c => Math.Abs(Canvas.GetLeft(c) - s.X) < 0.01 && Math.Abs(Canvas.GetTop(c) - s.Y) < 0.01);
            var brushes = mark.Children.OfType<System.Windows.Shapes.Shape>().Where(x => x.Visibility == Visibility.Visible)
                .SelectMany(x => new[] { x.Fill, x.Stroke }).OfType<SolidColorBrush>().Select(b => b.Color).ToList();
            Assert.Contains(Color.FromRgb(0xFF, 0x8C, 0x00), brushes);   // the ring
            Assert.Contains(VolcanoStyle.Fill, brushes);                  // the white outline
            Assert.Contains(VolcanoStyle.Edge, brushes);                  // the dark edge
            var ring = mark.Children.OfType<System.Windows.Shapes.Ellipse>().Single(e => e.Stroke is SolidColorBrush { Color: var c } && c == Color.FromRgb(0xFF, 0x8C, 0x00));
            Assert.Equal((VolcanoStyle.RingRadius + VolcanoStyle.RingWidth / 2) * 2, ring.Width);   // the same at both distances
            Assert.Equal(VolcanoStyle.RingWidth, ring.StrokeThickness);
        }
    });

    [Fact]
    public void OnlyNewEruptionsAreLabeled() => Sta.Run(() =>
    {
        var vm = NewVm();
        var canvas = NewCanvas();
        var layer = new VolcanoOverlayLayer(vm, canvas, Dispatcher.CurrentDispatcher);
        var projector = Over(Tonga);
        layer.Render(canvas, projector);

        Assert.Equal(["Pelorus Reef"], ShownLabels(canvas));
        Assert.Single(SampleMarkers(), m => m.Report?.Kind == EruptionKind.New);
        // Only the side facing the camera is drawn.
        var markers = SampleMarkers();
        int facing = markers.Count(m => FacesCamera(projector, m.Location));
        Assert.InRange(facing, 2, markers.Count - 1);
        Assert.Equal(facing, DrawnMarks(canvas).Count);

        // Turning the globe away from Tonga takes the label and the marks with it.
        layer.Render(canvas, Over(new GeoPosition(20, 2)));
        Assert.Empty(ShownLabels(canvas));
        Assert.Equal(markers.Count(m => FacesCamera(Over(new GeoPosition(20, 2)), m.Location)), DrawnMarks(canvas).Count);
    });

    [Fact]
    public void LabelsHaveAPlateOverTemperature() => Sta.Run(() =>
    {
        var vm = NewVm();
        var canvas = NewCanvas();
        var layer = new VolcanoOverlayLayer(vm, canvas, Dispatcher.CurrentDispatcher);
        layer.Render(canvas, Over(Tonga));
        var label = canvas.Children.OfType<TextBlock>().Single(t => t.Text == "Pelorus Reef");
        Assert.Null(label.Background);
        layer.OverTemperature = true;
        Assert.NotNull(label.Background);
        layer.OverTemperature = false;
        Assert.Equal(DependencyProperty.UnsetValue, label.ReadLocalValue(TextBlock.BackgroundProperty));
    });

    [Fact]
    public void AMarkerUnderTheMouseIsPickedWithItsHoverText() => Sta.Run(() =>
    {
        var vm = NewVm();
        var canvas = NewCanvas();
        var layer = new VolcanoOverlayLayer(vm, canvas, Dispatcher.CurrentDispatcher);
        var projector = Over(Tonga);
        var pelorus = Marker(Pelorus);
        var s = ScreenOf(projector, pelorus.Location);

        var hit = layer.HitTest(new Point(s.X + 6, s.Y + 6), projector, hover: true);
        Assert.NotNull(hit);
        Assert.Equal(VolcanoOverlayLayer.LayerId, hit!.LayerId);
        Assert.Same(layer.View.Markers.Single(m => m.Vnum == Pelorus), hit.Item);
        Assert.Equal(Hover(pelorus), hit.Tooltip);
        Assert.Null(layer.HitTest(new Point(s.X + 11, s.Y), projector, hover: true));   // just outside the 10 px

        // A marker on the far side is not picked, even where it would project.
        var far = Over(new GeoPosition(22, 2));
        Assert.False(FacesCamera(far, pelorus.Location));
        Assert.Null(layer.HitTest(ScreenOf(far, pelorus.Location), far, hover: false));
    });

    // ---------------------------------------------------------------- time, store and selection

    [Fact]
    public void ReplayShowsTheReportInForceThen() => Sta.Run(() =>
    {
        var vm = NewVm();
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        Assert.Equal(24, layer.View.Markers.Count);
        Assert.Equal("Weekly report for 26 Nov–2 Dec 2026 (Smithsonian / USGS).", vm.Layers.VolcanoesLegend);

        // The report was published on 2 December at 08:08 UTC; the alerts were first saved at Now.
        vm.Timeline.ReplayAt(new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(23, layer.View.Markers.Count);
        Assert.All(layer.View.Markers, m => Assert.Null(m.Alert));
        vm.Timeline.GoLiveCommand.Execute(null);
        Assert.Equal(24, layer.View.Markers.Count);
    });

    [Fact]
    public void BeforeTheFirstReportTheLegendSaysSo() => Sta.Run(() =>
    {
        var clock = new TestClock(new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));
        var store = new VolcanoStore(clock, VolcanoList.Bundled, null, new RecordingLog());
        store.AddReport(SampleReport());
        var vm = new MainViewModel(clock, new FakeSettingsStore(), volcanoes: store);
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        vm.Timeline.ReplayAt(new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Empty(layer.View.Markers);
        Assert.Equal("No volcano report saved from before this time.", vm.Layers.VolcanoesLegend);

        var empty = new MainViewModel(clock, new FakeSettingsStore());
        _ = new VolcanoOverlayLayer(empty, NewCanvas(), Dispatcher.CurrentDispatcher);
        Assert.Equal("No weekly report yet.", empty.Layers.VolcanoesLegend);
    });

    [Fact]
    public void AStoreChangeOnAFeedThreadRedrawsTheLayer() => StaAsync.Run(async () =>
    {
        var vm = NewVm(filled: false);
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        Assert.Empty(layer.View.Markers);
        await Task.Run(() =>
        {
            vm.Volcanoes.AddReport(SampleReport());
            vm.Volcanoes.AddAlerts(SampleAlerts());
        });
        await StaAsync.WaitUntil(() => layer.View.Markers.Count == 24);
        Assert.Equal(24, layer.View.Markers.Count);
        layer.Close();
        await Task.Run(() => vm.Volcanoes.AddAlerts([]));
        await Task.Delay(100);
        Assert.Equal(24, layer.View.Markers.Count);   // closed: no longer listening
    });

    [Fact]
    public void ASelectedVolcanoStaysOpenUntilItGoesOrTheLayerIsSwitchedOff() => Sta.Run(() =>
    {
        var vm = NewVm();
        var layer = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);
        var ahyi = layer.View.Markers.Single(m => m.Vnum == Ahyi);
        vm.Selection.Select(ahyi);

        // An events refresh does not close it.
        vm.Selection.ClearIfNotVisible(VisibleEvents.None);
        Assert.True(vm.Selection.IsOpen);
        Assert.Same(ahyi, vm.Selection.Selected);

        // A newer alert for it shows in the panel.
        var raised = SampleAlerts().Select(a => a.Vnum == Ahyi ? a with { AlertLevel = "WATCH", ColorCode = "ORANGE" } : a).ToList();
        vm.Volcanoes.AddAlerts(raised);
        layer.Refresh();
        Assert.True(vm.Selection.IsOpen);
        Assert.Contains(("USGS", "WATCH / ORANGE, notice sent 11 Dec 2026 00:21 UTC"), vm.Selection.Lines);

        // Its alert ends: the volcano is gone from the map, so the panel closes.
        vm.Volcanoes.AddAlerts(SampleAlerts().Where(a => a.Vnum != Ahyi).ToList());
        layer.Refresh();
        Assert.False(vm.Selection.IsOpen);

        // Switching the layer off closes a selected volcano, but not a selected quake.
        vm.Selection.Select(layer.View.Markers.Single(m => m.Vnum == Aira));
        layer.IsVisible = false;
        Assert.False(vm.Selection.IsOpen);
        layer.IsVisible = true;
        var quake = new Earthquake("q1", Now, new GeoPosition(0, 0), "M5", null, 5, 10, "", Now);
        vm.Selection.Select(quake);
        layer.IsVisible = false;
        Assert.Same(quake, vm.Selection.Selected);
    });

    // ---------------------------------------------------------------- the switch

    [Fact]
    public void OffByDefaultAndSaved()
    {
        Assert.False(new AppSettings().ShowVolcanoes);
        var store = new FakeSettingsStore();
        var layers = new LayersViewModel(store);
        Assert.False(layers.ShowVolcanoes);
        layers.ShowVolcanoes = true;
        Assert.True(store.Saved[^1].ShowVolcanoes);
        Assert.True(new LayersViewModel(store).ShowVolcanoes);
        layers.ShowVolcanoes = false;
        Assert.False(store.Saved[^1].ShowVolcanoes);
    }

    [Fact]
    public void LayersVolcanoesTurnsItOnWithoutSaving()
    {
        var options = LaunchOptions.Parse(["--layers", "Volcanoes"]);
        Assert.Null(options.Error);
        Assert.Equal(["volcanoes"], options.Layers);
        Assert.Contains("volcanoes", LaunchOptions.LayerNames);

        var store = new FakeSettingsStore();
        var layers = new LayersViewModel(store);
        layers.TurnOnForThisRun(options.Layers!);
        Assert.True(layers.ShowVolcanoes);
        layers.ShowCoastlines = false;   // an unrelated save must not persist the run-only layer
        Assert.False(store.Saved[^1].ShowVolcanoes);

        // A snapshot scene sets it like the others.
        SnapshotDiagnostic.SetLayers(layers, ["volcanoes"]);
        Assert.True(layers.ShowVolcanoes);
        SnapshotDiagnostic.SetLayers(layers, ["quakes"]);
        Assert.False(layers.ShowVolcanoes);
    }

    [Fact]
    public void TheStripHasTheButtonBetweenEonetAndLightning() => Sta.Run(() =>
    {
        var vm = NewVm();
        var strip = new LayerStrip { DataContext = vm };
        strip.Measure(new Size(400, 900));
        strip.Arrange(new Rect(0, 0, 400, 900));
        strip.UpdateLayout();
        var buttons = ((StackPanel)((Border)strip.Content).Child).Children.OfType<System.Windows.Controls.Primitives.ToggleButton>()
            .Select(b => b.Content as string).ToList();
        int volcanoes = buttons.IndexOf("Volcanoes");
        Assert.Equal(buttons.IndexOf("EONET storms") + 1, volcanoes);
        Assert.Equal(buttons.IndexOf("Lightning") - 1, volcanoes);
        var button = (System.Windows.Controls.Primitives.ToggleButton)strip.FindName("VolcanoesButton");
        Assert.False(button.IsChecked);
        vm.Layers.ShowVolcanoes = true;
        Assert.True(button.IsChecked);
        button.IsChecked = false;
        Assert.False(vm.Layers.ShowVolcanoes);

        // The key: the shapes, the USGS colors, both sources and the report's dates. (An open tip takes the button's data context.)
        _ = new VolcanoOverlayLayer(vm, NewCanvas(), Dispatcher.CurrentDispatcher);   // it names the report in the key
        var key = (Panel)button.ToolTip;
        key.DataContext = vm;
        key.Measure(new Size(500, 900));
        key.Arrange(new Rect(0, 0, 500, 900));
        key.UpdateLayout();
        var tip = string.Join(" ", key.Children.OfType<FrameworkElement>()
            .SelectMany(e => e is Panel p ? p.Children.OfType<TextBlock>() : e is TextBlock t ? [t] : []).Select(t => t.Text));
        foreach (var words in new[] { "new eruptive activity", "continuing eruptive activity",
                                      "Ring: the USGS aviation color code (yellow, orange or red).",
                                      "The alert level (Advisory, Watch, Warning) is on the card and when you point at the volcano.",
                                      "gray", "not in the newest weekly report", "Volcanoes in the newest weekly report", "Smithsonian Institution",
                                      "USGS Volcano Hazards Program", "Weekly report for 26 Nov–2 Dec 2026 (Smithsonian / USGS)." })
            Assert.True(tip.Contains(words, StringComparison.Ordinal), $"'{words}' is not in the key: {tip}");
        // The ring is the aviation color code, which is independent of the alert level (WATCH / RED is possible): no pairing.
        foreach (var words in new[] { "yellow (Advisory)", "orange (Watch)", "red (Warning)", "this week's" })
            Assert.False(tip.Contains(words, StringComparison.Ordinal), $"'{words}' is in the key: {tip}");

        // The icon is one the Windows symbol font can draw, as the other buttons' are.
        var symbols = new GlyphTypeface(new Uri(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguisym.ttf")));
        Assert.Contains(char.ConvertToUtf32((string)button.Tag, 0), symbols.CharacterToGlyphMap.Keys);
    });

    [Fact]
    public void TheDetailsPanelShowsTheUsgsLinkOnlyWithAnAlert() => Sta.Run(() =>
    {
        var vm = new SelectionViewModel(() => Now);
        var panel = new DetailsPanel { DataContext = vm };
        bool UsgsLinkShown(string firstLink = "Smithsonian page ↗")
        {
            panel.Measure(new Size(400, 900));
            panel.Arrange(new Rect(0, 0, 400, 900));
            panel.UpdateLayout();
            var link = (Hyperlink)panel.FindName("MoreLink");
            var holder = (TextBlock)link.Parent;
            Assert.Equal("USGS notice ↗", string.Concat(link.Inlines.OfType<Run>().Select(r => r.Text)));
            var source = (Hyperlink)panel.FindName("SourceLink");
            Assert.Equal(firstLink, string.Concat(source.Inlines.OfType<Run>().Select(r => r.Text)));
            return holder.Visibility == Visibility.Visible;
        }
        vm.Select(Marker(GreatSitkin));
        Assert.True(UsgsLinkShown());
        vm.Select(Marker(Aira));
        Assert.False(UsgsLinkShown());
        vm.Select(new Earthquake("q1", Now, new GeoPosition(0, 0), "M5", new Uri("https://example.org/q"), 5, 10, "", Now));
        Assert.False(UsgsLinkShown("Source page ↗"));   // other events keep their words
    });
}
