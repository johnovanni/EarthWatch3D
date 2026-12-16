using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using EarthWatch3D.App;
using EarthWatch3D.App.Controllers;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.App.Views;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Feeds.Nws;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using EarthWatch3D.Core.Storage;
using EarthWatch3D.Core.Temperature.Climate;
using GlobeCore.Feeds;
using GlobeCore.Regions;
using GlobeCore.Storage;
using Path = System.IO.Path;

namespace EarthWatch3D.Tests;

/// <summary>The card, the year bar and the graph in Climate, in the real window's content (never shown) at its default size.</summary>
[Collection(ViewTests.Name)]
public class ClimateCardTests
{
    /// <summary>The longest message with a map on the globe.</summary>
    private const string LongMessage = "Showing NASA's record from 9 Dec 2026. NASA's newer file couldn't be used; the app will look for another.";

    private sealed record Win(Grid Root, MainViewModel Vm)
    {
        public FrameworkElement Find(string name) => (FrameworkElement)Root.FindName(name);
        public Rect Bounds(FrameworkElement e) => e.TransformToAncestor(Root).TransformBounds(new Rect(e.RenderSize));

        /// <summary>Lays out the inside of a 1100 x 720 window. Twice: the strip's size moves the card.</summary>
        public void Layout(double width = 1084, double height = 681)
        {
            for (int i = 0; i < 2; i++)
            {
                Root.Measure(new Size(width, height));
                Root.Arrange(new Rect(0, 0, width, height));
                Root.UpdateLayout();
            }
        }
    }

    private static Win NewWindow(ClimateRecord? record, bool expanded = false)
    {
        var clock = new TestClock(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc));
        var vm = new MainViewModel(clock, new FakeSettingsStore());
        var paths = new AppPaths(new AppDataRoot(Path.Combine(Path.GetTempPath(), "ew3d-ccard-" + Guid.NewGuid().ToString("N"))));
        var zones = new ZoneCache(new FeedHttp(AppInfo.UserAgent, new SampleHttpHandler()), paths, clock, new RecordingLog());
        var window = new MainWindow(vm, new EventStore(clock), zones, new LiveLightningSource(new LightningBuffer(10), () => false),
            new ViewState(), new TaskCompletionSource<CurrentBoundaries>().Task, new RecordingLog());
        vm.Layers.IsExpanded = expanded;
        vm.Temperature.Record = record;
        foreach (var name in new[] { "USGS", "GDACS", "NHC", "NWS", "EONET", "GLM East", "GLM West", "MTG", "Clouds", "Temperature", "Climate", "Borders" })
            vm.Status.Apply(new FeedStatus(name, name.StartsWith("GLM") || name is "MTG" or "Temperature" ? FeedState.Idle : FeedState.Ok, clock.UtcNow, null, 0, clock.UtcNow));
        vm.Status.DownloadText = "Today: 123 MB";
        return new Win((Grid)window.Content, vm);
    }

    private static bool Shown(FrameworkElement e, FrameworkElement root)
    {
        for (DependencyObject? d = e; d is not null && d != root; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement { Visibility: not Visibility.Visible }) return false;
        return e.ActualWidth > 0 && e.ActualHeight > 0;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }

    private static List<TextBlock> Texts(FrameworkElement root) =>
        [.. Descendants(root).OfType<TextBlock>().Where(t => t.Text.Length > 0 && Shown(t, root))];

    [Theory, InlineData(false), InlineData(true)]
    public void InClimateTheYearBarReplacesTheTimeBarAndTheCardCoversNothing(bool expanded) => Sta.Run(() =>
    {
        var w = NewWindow(ClimateTestRecords.Full, expanded);
        var (card, strip, timeBar, yearBar, sunMoon) = (w.Find("TemperatureCard"), w.Find("Strip"), w.Find("Bar"), w.Find("YearBar"), w.Find("Card"));
        w.Vm.Layers.ShowTemperature = true;
        w.Layout();
        Assert.True(Shown(timeBar, w.Root) && Shown(sunMoon, w.Root) && !Shown(yearBar, w.Root));
        var row = w.Bounds(timeBar);

        w.Vm.Temperature.ShowsClimate = true;
        w.Vm.Temperature.SelectedYear = 2026;            // the longest label
        w.Vm.Temperature.ClimateMessage = LongMessage;   // the tallest the card gets
        w.Layout();
        Assert.True(Shown(yearBar, w.Root) && !Shown(timeBar, w.Root) && !Shown(sunMoon, w.Root));
        Assert.Equal(row, w.Bounds(yearBar));
        var area = w.Bounds(card);
        Assert.True(area.Top >= 0 && area.Bottom <= row.Top && area.Right <= 1084, $"the card is at {area}");
        Assert.False(area.IntersectsWith(w.Bounds(strip)), $"the card {area} covers the strip {w.Bounds(strip)}");

        w.Vm.Temperature.ShowsNow = true;
        w.Layout();
        Assert.True(Shown(timeBar, w.Root) && Shown(sunMoon, w.Root) && !Shown(yearBar, w.Root));
        w.Vm.Temperature.ShowsClimate = true;
        w.Vm.Layers.ShowTemperature = false;
        w.Layout();
        Assert.True(Shown(timeBar, w.Root) && Shown(sunMoon, w.Root) && !Shown(yearBar, w.Root) && !Shown(card, w.Root));
    });

    [Theory, InlineData(false), InlineData(true)]
    public void EverythingStillFitsInTheSmallestWindow(bool expanded) => Sta.Run(() =>
    {
        // The inside is smaller by Windows' frame and title bar, as 1100 x 720 is 1084 x 681 inside.
        double width = MainWindow.SmallestWidth - 16, height = MainWindow.SmallestHeight - 39;
        var w = NewWindow(ClimateTestRecords.WithMonthsOf2026(1), expanded);
        w.Vm.Layers.ShowTemperature = true;
        w.Vm.Temperature.ShowsClimate = true;
        w.Vm.Temperature.SelectedYear = 2026;            // with the line about few months
        w.Vm.Temperature.ClimateMessage = LongMessage;
        w.Vm.Status.DownloadText = "Today: 1.23 GB (limit reached)";
        w.Layout(width, height);
        var (card, bar, strip) = (w.Find("TemperatureCard"), (YearBar)w.Find("YearBar"), w.Find("Strip"));
        Rect area = w.Bounds(card), row = w.Bounds(bar);
        Assert.True(area.Top >= 0 && area.Height >= card.DesiredSize.Height - card.Margin.Top - card.Margin.Bottom - 0.5 && area.Bottom <= row.Top,
            $"the card is at {area}, the bar at {row}");
        Assert.Equal((height, width), (row.Bottom, row.Width));
        Assert.False(area.IntersectsWith(w.Bounds(strip)));
        Assert.True(w.Bounds(strip).Bottom <= row.Top);
        foreach (var t in Texts(card))
            Assert.True(w.Bounds(t).Top >= area.Top && w.Bounds(t).Bottom <= area.Bottom && t.DesiredSize.Height <= t.RenderSize.Height + t.Margin.Top + t.Margin.Bottom + 0.5, $"'{t.Text}' is cut off");
        Assert.All(Texts(bar), t => Assert.True(row.Contains(w.Bounds(t)), $"'{t.Text}' is at {w.Bounds(t)}"));
        Assert.True(((Slider)bar.FindName("YearSlider")).ActualWidth >= 80);

        w.Vm.Temperature.ShowsNow = true;   // the time bar too
        w.Layout(width, height);
        var timeBar = (TimeBar)w.Find("Bar");
        Assert.All(Texts(timeBar), t => Assert.True(row.Contains(w.Bounds(t)), $"'{t.Text}' is at {w.Bounds(t)}"));
        double timeSlider = ((Slider)timeBar.FindName("TimeSlider")).ActualWidth;
        Assert.True(timeSlider >= 80, $"the time slider is {timeSlider}");
    });

    [Fact]
    public void TheWindowHasThatSmallestSizeUnlessTheScreenIsSmaller()
    {
        Assert.Equal(new Size(MainWindow.SmallestWidth, MainWindow.SmallestHeight), MainWindow.SmallestSize(new Size(1920, 1040)));
        Assert.Equal(new Size(900, 480), MainWindow.SmallestSize(new Size(900, 480)));   // a small screen with large text
        Sta.Run(() =>
        {
            var window = Window.GetWindow(NewWindow(null).Root)!;
            var area = SystemParameters.WorkArea;
            Assert.Equal(MainWindow.SmallestSize(area.Size), new Size(window.MinWidth, window.MinHeight));
        });
    }

    [Fact]
    public void BothBarsShowTheSameDotsAndDownloadText() => Sta.Run(() =>
    {
        var w = NewWindow(ClimateTestRecords.Full);
        w.Vm.Layers.ShowTemperature = true;
        foreach (bool climate in new[] { false, true })
        {
            if (climate) w.Vm.Temperature.ShowsClimate = true;
            w.Layout();
            var area = Assert.Single(Descendants(w.Find(climate ? "YearBar" : "Bar")).OfType<StatusArea>());
            Assert.Equal(12, Descendants(area).OfType<Ellipse>().Count());
            Assert.Contains(Texts(area), t => t.Text == "Today: 123 MB");
            Assert.True(w.Bounds(area).Right <= 1084);
        }
    });

    [Fact]
    public void TheCardSaysEverythingInLargeLightTextAndCutsNothingOff() => Sta.Run(() =>
    {
        var w = NewWindow(ClimateTestRecords.Full);
        w.Vm.Layers.ShowTemperature = true;
        w.Vm.Temperature.ShowsClimate = true;
        w.Vm.Temperature.SelectedYear = 2026;
        w.Vm.Temperature.ClimateMessage = LongMessage;
        w.Layout();
        var card = w.Find("TemperatureCard");
        var texts = Texts(card);
        foreach (var s in new[] { "Now", "Climate", "Difference from the 1951–1980 average", "2026", "so far (Jan–Nov)", w.Vm.Temperature.GlobalMeanText,
                                  "−7.2", "+7.2", "average", "+4", "Gray: no data", "NASA's global average", w.Vm.Temperature.SourceText,
                                  "Live events, clouds and night shading are hidden", LongMessage })
            Assert.Contains(s, texts.Select(t => t.Text));
        Assert.DoesNotContain(texts, t => t.Text.Contains("NOAA") || t.Text == "Clouds and night shading are hidden" || t.Text == "Try again");
        Assert.True(texts.Single(t => t.Text == "2026").FontSize >= 36);
        foreach (var t in texts.Concat(Texts(w.Find("YearBar"))))
        {
            Assert.True(t.FontSize >= (t.FontFamily.Source == "Consolas" ? 12 : 13), $"'{t.Text}' is {t.FontSize}");
            var c = Assert.IsType<SolidColorBrush>(t.Foreground).Color;
            Assert.True(0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B > 127, $"'{t.Text}' is {c}");
            Assert.True(t.DesiredSize.Width <= t.RenderSize.Width + t.Margin.Left + t.Margin.Right + 0.5, $"'{t.Text}' is cut off");
            Assert.True(t.DesiredSize.Height <= t.RenderSize.Height + t.Margin.Top + t.Margin.Bottom + 0.5, $"'{t.Text}' is cut off below");
        }
        Assert.True(Shown((FrameworkElement)card.FindName("Graph"), card));
    });

    [Fact]
    public void TheLineAboutFewMonthsTakesItsRoomFromTheGraphSoTheCardKeepsItsSize() => Sta.Run(() =>
    {
        var w = NewWindow(ClimateTestRecords.WithMonthsOf2026(1));
        var t = w.Vm.Temperature;
        w.Vm.Layers.ShowTemperature = true;
        t.ShowsClimate = true;
        w.Layout();
        var card = w.Find("TemperatureCard");
        var graph = (FrameworkElement)card.FindName("Graph");
        var (size, height) = (card.RenderSize, graph.ActualHeight);
        Assert.DoesNotContain(Texts(card), x => x.Text.StartsWith("Only "));

        t.SelectedYear = 2026;       // as when Play reaches it
        w.Layout();
        var line = Assert.Single(Texts(card), x => x.Text == "Only 1 month so far: single months swing more than whole years.");
        Assert.True(line.DesiredSize.Height <= line.RenderSize.Height + line.Margin.Top + line.Margin.Bottom + 0.5);
        Assert.Equal(size, card.RenderSize);
        Assert.InRange(graph.ActualHeight, 80, height - 10);
        Assert.False(w.Bounds(line).IntersectsWith(w.Bounds(graph)));
        t.SelectedYear = 2025;
        w.Layout();
        Assert.Equal(height, graph.ActualHeight);
    });

    [Fact]
    public void WithNothingSavedTheMessageStandsWhereTheYearWillBeAndNothingMoves() => Sta.Run(() =>
    {
        var w = NewWindow(null);
        var t = w.Vm.Temperature;
        w.Vm.Layers.ShowTemperature = true;
        t.ShowsClimate = true;
        t.ClimateMessage = "Downloading NASA's record: 12 of about 26 MB";
        w.Layout();
        var card = w.Find("TemperatureCard");
        var size = card.RenderSize;
        var graph = (FrameworkElement)card.FindName("Graph");
        var tryAgain = (Button)card.FindName("TryAgainButton");
        Assert.False(Shown(graph, card) || Shown(tryAgain, card));
        Assert.Single(Texts(card), x => x.Text == "Downloading NASA's record: 12 of about 26 MB");
        Assert.False(((UIElement)((YearBar)w.Find("YearBar")).FindName("PlayButton")).IsEnabled);

        (t.ClimateMessage, t.CanTryAgain) = (ClimateController.FailedMessage, true);
        w.Layout();
        Assert.True(Shown(tryAgain, card));
        Assert.True(tryAgain.ActualHeight >= 32 && tryAgain.ActualWidth >= 90);
        bool asked = false;
        t.TryAgainRequested += (_, _) => asked = true;
        tryAgain.Command.Execute(null);
        Assert.True(asked);
        Assert.Equal(size, card.RenderSize);

        (t.ClimateMessage, t.CanTryAgain, t.Record) = (null, false, ClimateTestRecords.Full);
        w.Layout();
        Assert.True(Shown(graph, card) && !Shown(tryAgain, card));
        Assert.Equal(size, card.RenderSize);
    });

    [Fact]
    public void TheSwitchIsEasyToHitAndShowsTheView() => Sta.Run(() =>
    {
        var w = NewWindow(ClimateTestRecords.Full);
        w.Vm.Layers.ShowTemperature = true;
        w.Layout();
        var card = w.Find("TemperatureCard");
        var (now, climate) = ((RadioButton)card.FindName("NowButton"), (RadioButton)card.FindName("ClimateButton"));
        foreach (var b in new[] { now, climate }) Assert.True(b.ActualHeight >= 32 && b.ActualWidth >= 80, $"{b.Content} is {b.RenderSize}");
        Assert.Equal((true, false), (now.IsChecked, climate.IsChecked));
        Assert.Contains("A download that has begun is finished and kept, even if you go back to Now.", (string)climate.ToolTip);
        climate.IsChecked = true;
        Assert.True(w.Vm.Temperature.IsClimate);
        Assert.Equal((false, true), (now.IsChecked, climate.IsChecked));
        now.IsChecked = true;
        Assert.Equal((false, true, false), (w.Vm.Temperature.IsClimate, now.IsChecked, climate.IsChecked));
        climate.IsChecked = true;
        w.Vm.Layers.ShowTemperature = false;   // switched off and on: Now
        w.Vm.Layers.ShowTemperature = true;
        Assert.Equal((true, false), (now.IsChecked, climate.IsChecked));
    });

    [Fact]
    public void TheYearBarMovesAndFollowsTheYear() => Sta.Run(() =>
    {
        var w = NewWindow(null);
        var vm = w.Vm.Temperature;
        w.Vm.Layers.ShowTemperature = true;
        vm.ShowsClimate = true;
        w.Layout();
        vm.Record = ClimateTestRecords.Full;             // arrives while the bar is there
        w.Layout();
        Assert.Equal(2025, vm.SelectedYear);             // the slider taking its new range does not move the year
        var bar = (YearBar)w.Find("YearBar");
        var slider = (Slider)bar.FindName("YearSlider");
        Assert.Equal((1880.0, 2026.0, 2025.0, 1.0, 10.0), (slider.Minimum, slider.Maximum, slider.Value, slider.SmallChange, slider.LargeChange));
        Assert.True(slider.ActualWidth >= 300, $"the slider is {slider.ActualWidth}");
        Assert.True(Shown((FrameworkElement)bar.FindName("Marks"), bar));
        slider.Value = 1950;
        Assert.Equal(1950, vm.SelectedYear);
        double width = slider.ActualWidth;

        var (back, play, forward) = ((Button)bar.FindName("BackButton"), (Button)bar.FindName("PlayButton"), (Button)bar.FindName("ForwardButton"));
        foreach (var b in new[] { back, play, forward }) Assert.True(b.ActualHeight >= 32 && b.ActualWidth >= 44, $"{b.Name} is {b.RenderSize}");
        forward.Command.Execute(forward.CommandParameter);
        Assert.Equal((1951, 1951.0), (vm.SelectedYear, slider.Value));
        back.Command.Execute(back.CommandParameter);
        Assert.Equal(1950, vm.SelectedYear);

        play.Command.Execute(null);
        w.Layout();
        Assert.Contains(Texts(bar), t => t.Text.Contains("Pause"));
        vm.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((true, 1954.0), (vm.IsPlayingYears, slider.Value));   // the slider that follows does not stop it
        slider.Value = 2026;
        w.Layout();
        Assert.False(vm.IsPlayingYears);
        Assert.Contains(Texts(bar), t => t.Text.Contains("Play"));
        Assert.Contains(Texts(bar), t => t.Text == "2026" && t.FontSize >= 24);
        Assert.Contains(Texts(bar), t => t.Text == "so far (Jan–Nov)");
        Assert.Equal(width, slider.ActualWidth);                           // nor does the longer label squeeze it
    });

    // ---------------------------------------------------------------- the graph

    private static TemperatureViewModel FullRecord() => new() { IsOn = true, View = TemperatureView.Climate, Record = ClimateTestRecords.Full };

    private static ClimateGraph NewGraph(TemperatureViewModel vm)
    {
        var graph = new ClimateGraph { Width = 350, Height = 130 };
        graph.SetBinding(ClimateGraph.PointsProperty, new Binding(nameof(vm.GraphPoints)) { Source = vm });
        graph.SetBinding(ClimateGraph.SelectedYearProperty, new Binding(nameof(vm.SelectedYear)) { Source = vm });
        graph.Measure(new Size(350, 130));
        graph.Arrange(new Rect(0, 0, 350, 130));
        graph.UpdateLayout();
        return graph;
    }

    private static (int R, int G, int B) PixelAt(ClimateGraph graph, Point at)
    {
        graph.UpdateLayout();
        var image = new RenderTargetBitmap(350, 130, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 350, 130));
        image.Render(back);
        image.Render(graph);
        var p = new byte[4];
        image.CopyPixels(new Int32Rect((int)at.X, (int)at.Y, 1, 1), p, 4, 0);
        return (p[2], p[1], p[0]);
    }

    [Fact]
    public void TheGraphRunsFromTheFirstYearToTheLastAndWarmerIsHigher() => Sta.Run(() =>
    {
        var vm = FullRecord();
        var graph = NewGraph(vm);
        var places = vm.GraphPoints.Select(graph.Place).ToList();
        Assert.Equal(places.OrderBy(p => p.X), places);
        Assert.All(places, p => Assert.True(p is { X: >= 30 and <= 350, Y: >= 0 and <= 130 }, $"{p}"));
        Assert.True(places[^1].X - places[0].X > 280);
        for (int i = 1; i < places.Count; i++)
            Assert.Equal(Math.Sign(vm.GraphPoints[i].Celsius - vm.GraphPoints[i - 1].Celsius), Math.Sign(places[i - 1].Y - places[i].Y));
        foreach (var p in vm.GraphPoints) Assert.Equal(p.Year, graph.YearAt(graph.Place(p).X));
        Assert.Equal((1880, 2026), (graph.YearAt(-50), graph.YearAt(900)));
    });

    [Fact]
    public void ThePartYearIsHollowAndTheSelectedYearHasADot() => Sta.Run(() =>
    {
        var vm = FullRecord();
        vm.SelectedYear = 1944;
        var graph = NewGraph(vm);
        var (y1944, y1917, part) = (graph.Place(vm.GraphPoints[1944 - 1880]), graph.Place(vm.GraphPoints[1917 - 1880]), graph.Place(vm.GraphPoints[^1]));
        Assert.Equal((255, 255, 255), PixelAt(graph, y1944));
        Assert.NotEqual((255, 255, 255), PixelAt(graph, y1917));
        AssertHollow();
        vm.SelectedYear = 1917;                     // the dot follows the year
        Assert.Equal((255, 255, 255), PixelAt(graph, y1917));
        Assert.NotEqual((255, 255, 255), PixelAt(graph, y1944));
        vm.SelectedYear = 2026;                     // selected it is larger, but still hollow
        AssertHollow();

        void AssertHollow()
        {
            var middle = PixelAt(graph, part);
            Assert.True(middle.R + middle.G + middle.B < 200, $"the part year's middle is {middle}");
        }
    });

    [Fact]
    public void TheGraphsLastYearIsLabeledSoFarWithTheRingThatMarksIt() => Sta.Run(() =>
    {
        var graph = NewGraph(FullRecord());
        Assert.Equal("2026 so far", graph.LastYearLabel);
        var key = graph.KeyPlace!.Value;
        Assert.InRange(key.Y, 112, 128);          // in the row of years, left of its label
        Assert.InRange(key.X, 200, 300);
        var (r, g, b) = PixelAt(graph, key + new Vector(ClimateGraph.PartYearRadius, 0));
        Assert.True(b > 120 && b - r > 30, $"{r},{g},{b}");
        var middle = PixelAt(graph, key);
        Assert.True(middle.R + middle.G + middle.B < 200, $"{middle}");

        var whole = NewGraph(new TemperatureViewModel { Record = ClimateTestRecords.UpTo(2025) });
        Assert.Equal(("2025", null), (whole.LastYearLabel, whole.KeyPlace));
    });

    [Fact]
    public void NoLineIsDrawnAcrossYearsThatAreMissing() => Sta.Run(() =>
    {
        // The offline sample's four years. A straight line from 1881 to 2025 would be made up.
        var vm = new TemperatureViewModel { Record = new ClimateRecord(ClimateTestRecords.SampleYears, DateTime.UtcNow) };
        vm.SelectedYear = 2026;
        var graph = NewGraph(vm);
        Point a = graph.Place(vm.GraphPoints[1]), b = graph.Place(vm.GraphPoints[2]);
        foreach (double t in new[] { 0.3, 0.4, 0.6, 0.7 })
        {
            var (r, g, blue) = PixelAt(graph, a + t * (b - a));
            Assert.True(r + g + blue < 250, $"{t}: {r},{g},{blue}");   // at most a grid line
        }
    });

    [Fact]
    public void ChoosingAYearOnTheGraphStopsPlayAndTheDotStillFollows() => Sta.Run(() =>
    {
        var vm = FullRecord();
        var graph = NewGraph(vm);
        vm.PlayYearsCommand.Execute(null);
        graph.Choose(graph.Place(vm.GraphPoints[1917 - 1880]).X);
        Assert.Equal((1917, false), (vm.SelectedYear, vm.IsPlayingYears));
        vm.SelectedYear = 1950;
        Assert.Equal(1950, graph.SelectedYear);
    });

    [Fact]
    public void AtTheFirstYearShownBothTheDotAndThePartYearsRingAreSeen() => Sta.Run(() =>
    {
        var vm = FullRecord();   // 2025, beside 2026
        var graph = NewGraph(vm);
        Point ring = graph.Place(vm.GraphPoints[^1]), dot = graph.Place(vm.GraphPoints[^2]);
        // All the way round, the ring is light blue, not the dot's white.
        for (int a = 0; a < 360; a += 30)
        {
            var at = ring + ClimateGraph.PartYearRadius * new Vector(Math.Cos(a * Math.PI / 180), Math.Sin(a * Math.PI / 180));
            var (r, g, b) = PixelAt(graph, at);
            Assert.True(b > 120 && b - r > 30, $"{a}°: {r},{g},{b}");
        }
        Assert.Equal((255, 255, 255), PixelAt(graph, dot + 2.5 * Unit(dot - ring)));

        static Vector Unit(Vector v) { v.Normalize(); return v; }
    });

    [Fact]
    public void AnEmptyGraphDrawsNothingAndDoesNotFail() => Sta.Run(() =>
    {
        var graph = NewGraph(new TemperatureViewModel());
        Assert.Equal((0, 0, 0), PixelAt(graph, new Point(175, 60)));
        Assert.Equal(0, graph.YearAt(100));
        var one = NewGraph(new TemperatureViewModel { Record = new ClimateRecord([ClimateTestRecords.SampleYears[2]], DateTime.UtcNow) });
        Assert.Equal(2025, one.YearAt(100));
        PixelAt(one, new Point(175, 60));
    });
}
