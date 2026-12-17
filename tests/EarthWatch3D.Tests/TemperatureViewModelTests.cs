using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstroCore.Earth;
using EarthWatch3D.App;
using EarthWatch3D.App.Controllers;
using EarthWatch3D.App.Diagnostics;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.App.Views;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Feeds.Nws;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using EarthWatch3D.Core.Storage;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Feeds;
using GlobeCore.Regions;
using GlobeCore.Storage;

namespace EarthWatch3D.Tests;

internal static class TemperatureTestMaps
{
    public static DateTime Hour(int h) => new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc).AddHours(h);

    /// <summary>A map of <paramref name="celsius"/> everywhere, valid at that hour of 15 December 2026.</summary>
    public static TemperatureMap Map(int hour, float celsius = 10) =>
        new(Hour(hour), Hour(hour / 6 * 6), new ScalarGrid(4, 3, 90, -90, 0, 90, [.. Enumerable.Repeat(celsius, 12)]));
}

[Collection(ViewTests.Name)]
public class TemperatureViewModelTests
{
    [Fact]
    public void StartsOffInNowWithNothingToSay()
    {
        var vm = new TemperatureViewModel();
        Assert.False(vm.IsOn);
        Assert.Equal(TemperatureView.Now, vm.View);
        Assert.False(vm.IsClimate);
        Assert.Equal("Temperature", vm.Title);
        Assert.Equal("", vm.Detail);
        Assert.Null(vm.Message);
        Assert.Null(vm.Map);
    }

    [Fact]
    public void ClimateOnlyWhileItIsOn()
    {
        var vm = new TemperatureViewModel { View = TemperatureView.Climate };
        Assert.False(vm.IsClimate);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.IsOn = true;
        Assert.True(vm.IsClimate);
        Assert.Contains(nameof(TemperatureViewModel.IsClimate), changed);
        vm.View = TemperatureView.Now;
        Assert.False(vm.IsClimate);
    }

    [Fact]
    public void DetailNamesTheHourOfTheMapAndTheSourceSaysItIsAModel()
    {
        var vm = new TemperatureViewModel { IsOn = true };
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Map = TemperatureTestMaps.Map(19);
        Assert.Equal("Air 2 m above ground, 15 Dec 19:00 UTC", vm.Detail);
        Assert.Contains(nameof(TemperatureViewModel.Detail), changed);
        Assert.Equal("NOAA GFS weather model, not thermometer readings", vm.SourceText);
    }

    [Fact]
    public void TheReadingIsTheTemperatureAndThePlace()
    {
        Assert.Equal("41 °F (5 °C) · 45.0°N 93.3°W", TemperatureViewModel.NowReading(5, new GeoPosition(45, -93.3)));
        Assert.Equal("No data · 45.0°N 93.3°W", TemperatureViewModel.NowReading(double.NaN, new GeoPosition(45, -93.3)));
    }

    // ---------------------------------------------------------------- the button

    [Fact]
    public void TheSwitchIsOffByDefaultAndSaved()
    {
        var store = new FakeSettingsStore();
        var vm = new MainViewModel(new TestClock(TemperatureTestMaps.Hour(19)), store);
        Assert.False(vm.Layers.ShowTemperature);
        Assert.False(vm.Temperature.IsOn);

        vm.Layers.ShowTemperature = true;
        Assert.True(vm.Temperature.IsOn);
        Assert.True(store.Saved[^1].ShowTemperature);

        var again = new MainViewModel(new TestClock(TemperatureTestMaps.Hour(19)), store);
        Assert.True(again.Layers.ShowTemperature);
        Assert.True(again.Temperature.IsOn);                        // on from the start
        Assert.Equal(TemperatureView.Now, again.Temperature.View);   // always opens in Now

        again.Layers.ShowTemperature = false;
        Assert.False(again.Temperature.IsOn);
        Assert.False(store.Saved[^1].ShowTemperature);
    }

    [Fact]
    public void LayersTemperatureTurnsItOnWithoutSaving()
    {
        var store = new FakeSettingsStore();
        var vm = new MainViewModel(new TestClock(TemperatureTestMaps.Hour(19)), store);
        vm.Layers.TurnOnForThisRun(LaunchOptions.Parse(["--layers", "Temperature,coastlines"]).Layers!);
        Assert.True(vm.Layers.ShowTemperature);
        Assert.True(vm.Temperature.IsOn);
        Assert.Equal(0, store.SaveCount);
        vm.Layers.ShowPlates = true;   // an unrelated save must not persist the run-only layer
        Assert.False(store.Saved[^1].ShowTemperature);
    }

    // ---------------------------------------------------------------- the legend

    [Fact]
    public void EachLegendTickHasTheColorDrawnForItsValue()
    {
        var legend = ColorLegend.Now;
        Assert.Equal([("−40", "−40"), ("−4", "−20"), ("32", "0"), ("68", "20"), ("104", "40"), ("122", "50")],
            legend.Ticks.Select(t => (t.Fahrenheit, t.Celsius)));
        foreach (var tick in legend.Ticks)
        {
            // The label's place along the bar is the value's place on the scale.
            Assert.Equal((tick.Value + 40) / 90 * ColorLegend.BarWidth, tick.X, 9);
            var stop = Assert.Single(legend.Brush.GradientStops, s => Math.Abs(s.Offset - tick.X / ColorLegend.BarWidth) < 1e-9);
            Assert.Equal(ColorScale.Now.Argb(tick.Value), Argb(stop.Color));
        }
    }

    [Fact]
    public void TheLegendIsTheScaleAllTheWayAlong()
    {
        // Between two stops WPF mixes the two colors linearly, as the scale does.
        var stops = ColorLegend.Now.Brush.GradientStops.OrderBy(s => s.Offset).ToList();
        Assert.Equal((0.0, 1.0), (stops[0].Offset, stops[^1].Offset));
        Assert.Equal(ColorInterpolationMode.SRgbLinearInterpolation, ColorLegend.Now.Brush.ColorInterpolationMode);
        for (double v = -40; v <= 50; v += 0.25)
        {
            double at = (v + 40) / 90;
            int i = stops.FindLastIndex(s => s.Offset <= at + 1e-12);
            var (a, b) = (stops[Math.Min(i, stops.Count - 2)], stops[Math.Min(i, stops.Count - 2) + 1]);
            double t = (at - a.Offset) / (b.Offset - a.Offset);
            uint c = ColorScale.Now.Argb(v);
            Assert.InRange((byte)(c >> 16) - (a.Color.R + (b.Color.R - a.Color.R) * t), -1, 1);
            Assert.InRange((byte)(c >> 8) - (a.Color.G + (b.Color.G - a.Color.G) * t), -1, 1);
            Assert.InRange((byte)c - (a.Color.B + (b.Color.B - a.Color.B) * t), -1, 1);
        }
    }

    [Fact]
    public void TheBarOnTheCardIsDrawnInTheGlobesColors() => Sta.Run(() =>
    {
        var card = new TemperatureCard { DataContext = new TemperatureViewModel { IsOn = true } };
        var root = new Grid { Children = { card } };
        root.Measure(new Size(600, 400));
        root.Arrange(new Rect(0, 0, 600, 400));
        root.UpdateLayout();
        var bar = (FrameworkElement)card.FindName("Bar");
        Assert.Equal(ColorLegend.BarWidth, bar.ActualWidth);
        var image = new RenderTargetBitmap(600, 400, 96, 96, PixelFormats.Pbgra32);
        image.Render(root);
        var origin = bar.TranslatePoint(new Point(0, bar.ActualHeight / 2), root);
        var pixel = new byte[4];
        foreach (int x in new[] { 1, 33, 67, 100, 133, 167, 200, 233, 267, 298 })
        {
            int column = (int)origin.X + x;
            image.CopyPixels(new Int32Rect(column, (int)origin.Y, 1, 1), pixel, 4, 0);
            uint c = ColorScale.Now.Argb(-40 + (column + 0.5 - origin.X) * 90 / ColorLegend.BarWidth);
            Assert.True(Math.Abs(pixel[2] - (byte)(c >> 16)) <= 3, $"{x}: {pixel[2]},{pixel[1]},{pixel[0]} not {c:X8}, origin {origin}");
            Assert.InRange(pixel[1] - (byte)(c >> 8), -3, 3);
            Assert.InRange(pixel[0] - (byte)c, -3, 3);
        }
    });

    [Fact]
    public void NothingOnTheCardMovesWhenALineComesOrGoes() => Sta.Run(() =>
    {
        var vm = new TemperatureViewModel { IsOn = true, Map = TemperatureTestMaps.Map(19) };
        var card = new TemperatureCard { DataContext = vm };
        var root = new Grid { Children = { card } };   // the card sits at the bottom, as in the window
        var (bar, size) = Layout();
        foreach (var message in new[] { TemperatureController.LoadingMessage, TemperatureController.PausedMessage, "No temperature map for 19:00 UTC. Still trying." })
            foreach (var map in new[] { TemperatureTestMaps.Map(19), null })
            {
                (vm.Message, vm.Map) = (message, map);
                Assert.Equal((bar, size), Layout());
                var line = Texts(card).Single(t => t.Text == message);
                Assert.Equal(Visibility.Visible, line.Visibility);
                Assert.True(line.DesiredSize.Width <= line.ActualWidth + 0.5, $"'{message}' is cut off");
            }

        (Point, Size) Layout()
        {
            root.Measure(new Size(600, 400));
            root.Arrange(new Rect(0, 0, 600, 400));
            root.UpdateLayout();
            return (((FrameworkElement)card.FindName("Bar")).TranslatePoint(new Point(0, 0), root), card.RenderSize);
        }
    });

    [Fact]
    public void TheCardSaysThatCloudsAndNightAreHidden() => Sta.Run(() =>
    {
        var card = new TemperatureCard { DataContext = new TemperatureViewModel { IsOn = true } };
        card.Measure(new Size(600, 400));
        card.Arrange(new Rect(0, 0, 600, 400));
        Assert.Contains(Texts(card), t => t.Text == "Clouds and night shading are hidden" && t.Visibility == Visibility.Visible);
    });

    private static IEnumerable<TextBlock> Texts(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is TextBlock t) yield return t;
            foreach (var inner in Texts(child)) yield return inner;
        }
    }

    private static uint Argb(Color c) => (uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | c.B;

    // ---------------------------------------------------------------- the card in the window

    [Theory, InlineData(false), InlineData(true)]
    public void TheCardShowsOnlyWhileOnAndOverlapsNothingInTheDefaultWindow(bool expandedStrip) => Sta.Run(() =>
    {
        var clock = new TestClock(TemperatureTestMaps.Hour(19));
        var vm = new MainViewModel(clock, new FakeSettingsStore());
        var paths = new AppPaths(new AppDataRoot(Path.Combine(Path.GetTempPath(), "ew3d-tcard-" + Guid.NewGuid().ToString("N"))));
        var zones = new ZoneCache(new FeedHttp(AppInfo.UserAgent, new SampleHttpHandler()), paths, clock, new RecordingLog());
        var window = new MainWindow(vm, new EventStore(clock), zones, new LiveLightningSource(new LightningBuffer(10), () => false),
            new ViewState(), new TaskCompletionSource<CurrentBoundaries>().Task, new RecordingLog());
        var root = (Grid)window.Content;
        var card = (TemperatureCard)root.FindName("TemperatureCard");
        Assert.Contains(card, window.Scene.HoverBlockers);
        vm.Layers.IsExpanded = expandedStrip;
        Layout();
        Assert.False(Shown(card));

        vm.Layers.ShowTemperature = true;
        vm.Temperature.Map = TemperatureTestMaps.Map(19);
        vm.Temperature.Message = "No temperature map for 19:00 UTC. Still trying.";   // every line at once: the tallest the card gets
        vm.Selection.Select(new WeatherAlert("a1", clock.UtcNow, new GeoPosition(0, 0), "Tornado Warning", null, "Tornado Warning",
            "Extreme", clock.UtcNow, clock.UtcNow.AddHours(1), null, [], [], string.Join(" ", Enumerable.Repeat("Take cover now.", 200))));
        Layout();
        Assert.True(Shown(card));

        var area = Bounds(card);
        Assert.True(area.Width > 300 && area.Height > 100, $"the card is {area}");
        Assert.True(area.Left >= 0 && area.Top >= 0 && area.Bottom <= Bounds((FrameworkElement)root.FindName("Bar")).Top, $"the card is at {area}");
        foreach (var name in new[] { "Strip", "Bar", "Details", "Card" })
        {
            var other = Bounds((FrameworkElement)root.FindName(name));
            Assert.True(other is { Width: > 0, Height: > 0 }, $"{name} is laid out");
            Assert.False(area.IntersectsWith(other), $"the card {area} overlaps {name} {other}");
        }

        vm.Layers.ShowTemperature = false;
        Layout();
        Assert.False(Shown(card));

        // The inside of a 1100 x 720 window. Twice: the strip's size moves the card.
        void Layout()
        {
            for (int i = 0; i < 2; i++)
            {
                root.Measure(new Size(1084, 681));
                root.Arrange(new Rect(0, 0, 1084, 681));
                root.UpdateLayout();
            }
        }
        Rect Bounds(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
        static bool Shown(FrameworkElement e) => e.Visibility == Visibility.Visible && e.ActualHeight > 0;
    });

    [Fact]
    public void TheStripButtonIsTheSwitch() => Sta.Run(() =>
    {
        var vm = new MainViewModel(new TestClock(TemperatureTestMaps.Hour(19)), new FakeSettingsStore());
        var strip = new LayerStrip { DataContext = vm };
        strip.Measure(new Size(800, 600));
        strip.Arrange(new Rect(0, 0, 800, 600));
        strip.UpdateLayout();
        var button = (ToggleButton)strip.FindName("TemperatureButton");
        Assert.Equal("Temperature", button.Content);
        Assert.False(button.IsChecked);
        button.IsChecked = true;
        Assert.True(vm.Temperature.IsOn);

        var tip = string.Join(" ", ((Panel)button.ToolTip).Children.OfType<TextBlock>().Select(t => t.Text));
        Assert.Contains("NOAA GFS", tip);
        Assert.Contains("about 22 MB a day while on", tip);
        Assert.Contains("(about 150 MB for a whole week of replay)", tip);
        Assert.Contains("about 26 MB the first time and for each newer record", tip);
        Assert.Contains("A download that has begun is finished and kept, even if you switch Temperature off.", tip);

        // The icon is one the Windows symbol font can draw (the app's own font has no pictures, so WPF falls back to it).
        var symbols = new GlyphTypeface(new Uri(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguisym.ttf")));
        Assert.Contains(char.ConvertToUtf32((string)button.Tag, 0), symbols.CharacterToGlyphMap.Keys);
    });
}

/// <summary>When the Now maps are fetched, loaded, shown and removed.</summary>
public class TemperatureControllerTests
{
    private static DateTime Hour(int h) => TemperatureTestMaps.Hour(h);

    private sealed class Rig
    {
        private readonly ConcurrentDictionary<DateTime, TaskCompletionSource> _held = new();
        public TestClock Clock { get; } = new(Hour(19).AddMinutes(10));
        public ConcurrentDictionary<DateTime, TemperatureMap> Stored { get; } = new();
        public ConcurrentQueue<(DateTime Hour, int Thread)> Reads { get; } = new();
        public int FeedRuns { get; set; }
        public bool LimitReached { get; set; }
        public MainViewModel Vm { get; }
        public TemperatureController Controller { get; }
        public TemperatureViewModel Temperature => Vm.Temperature;

        public Rig(params int[] storedHours)
        {
            foreach (int h in storedHours) Stored[Hour(h)] = TemperatureTestMaps.Map(h);
            Vm = new MainViewModel(Clock, new FakeSettingsStore());
            Controller = new TemperatureController(Vm, Read, () => FeedRuns++, () => LimitReached, new RecordingLog());
        }

        private TemperatureMap? Read(DateTime hour)
        {
            var map = Stored.GetValueOrDefault(hour);   // what the store has now, even if the answer is held back
            _held.TryGetValue(hour, out var gate);
            Reads.Enqueue((hour, Environment.CurrentManagedThreadId));
            gate?.Task.Wait(TimeSpan.FromSeconds(10));
            return map;
        }

        /// <summary>Makes reads of this hour that start from now on wait until the returned source is completed.</summary>
        public TaskCompletionSource Hold(int hour) => _held[Hour(hour)] = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Reads of this hour that start from now on do not wait (the ones already held still do).</summary>
        public void StopHolding(int hour) => _held.TryRemove(Hour(hour), out _);

        /// <summary>The feed saves a map and says so.</summary>
        public void Arrives(int hour) { Stored[Hour(hour)] = TemperatureTestMaps.Map(hour); Controller.OnMapReady(Hour(hour)); }

        public void LiveAt(DateTime utc) { Clock.UtcNow = utc; Vm.Tick(); }

        public void Feed(FeedState state, DateTime? askedFor = null) => Controller.OnFeedStatus(
            new FeedStatus("Temperature", state, null, state is FeedState.Retrying or FeedState.Failing ? "x" : null, 0, Clock.UtcNow),
            askedFor ?? GfsFile.NearestHour(Controller.FeedDisplayTime()));

        public Task Shows(int hour) => StaAsync.WaitUntil(() => Temperature.Map?.ValidUtc == Hour(hour));
        public Task Says(string message) => StaAsync.WaitUntil(() => Temperature.Message == message);
        /// <summary>This many reads (of any hour) have looked in the store.</summary>
        public Task Started(int reads) => StaAsync.WaitUntil(() => Reads.Count >= reads);
        /// <summary>Every read has ended and its result has been taken in, except those still held.</summary>
        public Task Settled(int held = 0) => StaAsync.WaitUntil(() => Controller.PendingReads == held);
    }

    private const string Loading = "Loading temperatures…", Paused = "Paused: daily download limit reached";

    [Fact]
    public void OnWithASavedMapShowsItReadOffTheUiThread() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19);
        Assert.False(rig.Controller.Wanted);
        Assert.Empty(rig.Reads);
        rig.Vm.Layers.ShowTemperature = true;
        Assert.True(rig.Controller.Wanted);
        await rig.Shows(19);
        Assert.Equal("Air 2 m above ground, 15 Dec 19:00 UTC", rig.Temperature.Detail);
        Assert.Null(rig.Temperature.Message);
        Assert.False(rig.Temperature.IsLoading);
        Assert.DoesNotContain(rig.Reads, r => r.Thread == Environment.CurrentManagedThreadId);

        rig.Vm.Layers.ShowTemperature = false;
        Assert.False(rig.Controller.Wanted);
        Assert.Null(rig.Temperature.Map);
        Assert.Equal("", rig.Temperature.Detail);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void WithNoMapItSaysLoadingThenShowsTheOneTheFeedFetches() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Settled();
        Assert.Equal(Loading, rig.Temperature.Message);
        Assert.Equal("", rig.Temperature.Detail);
        Assert.True(rig.Temperature.IsLoading);

        // Another hour is better than none, under its own name, and the wanted one is still on its way.
        rig.Arrives(18);
        await rig.Settled();
        Assert.Equal("Air 2 m above ground, 15 Dec 18:00 UTC", rig.Temperature.Detail);
        Assert.Equal(Loading, rig.Temperature.Message);
        Assert.True(rig.Temperature.IsLoading);

        rig.Arrives(19);
        await rig.Settled();
        Assert.Equal("Air 2 m above ground, 15 Dec 19:00 UTC", rig.Temperature.Detail);
        Assert.Null(rig.Temperature.Message);
        Assert.False(rig.Temperature.IsLoading);
    });

    [Fact]
    public void TheCardNamesTheMapsHourWhileTheClockRunsAhead() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        rig.LiveAt(Hour(23));
        await rig.Says(Loading);
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        Assert.Equal("Air 2 m above ground, 15 Dec 19:00 UTC", rig.Temperature.Detail);

        rig.Stored[Hour(23)] = TemperatureTestMaps.Map(23);
        rig.Controller.OnMapReady(Hour(23));
        await rig.Shows(23);
        Assert.Equal("Air 2 m above ground, 15 Dec 23:00 UTC", rig.Temperature.Detail);
        Assert.Null(rig.Temperature.Message);
    });

    [Theory, InlineData(FeedState.Retrying), InlineData(FeedState.Failing)]
    public void AFailedHourRemovesTheOldMapAndSaysSo(FeedState state) => StaAsync.Run(async () =>
    {
        var rig = new Rig(18);
        rig.LiveAt(Hour(18));
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(18);
        rig.LiveAt(Hour(19));
        await rig.Says(Loading);
        Assert.NotNull(rig.Temperature.Map);   // the last map stays until the fetch has failed
        rig.Feed(state);
        Assert.Null(rig.Temperature.Map);
        Assert.Equal("No temperature map for 19:00 UTC. Still trying.", rig.Temperature.Message);
        Assert.Equal("", rig.Temperature.Detail);
        Assert.False(rig.Temperature.IsLoading);

        // Still failing a minute later: the message stays, it does not go back to loading.
        rig.LiveAt(Hour(19).AddMinutes(1));
        rig.Feed(state);
        Assert.Equal("No temperature map for 19:00 UTC. Still trying.", rig.Temperature.Message);

        rig.Stored[Hour(19)] = TemperatureTestMaps.Map(19);
        rig.Controller.OnMapReady(Hour(19));
        await rig.Shows(19);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void AFailureDoesNotRemoveTheMapOfTheHourShown() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        rig.Feed(FeedState.Failing);
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void AFailureForTheHourBeforeIsNotThisHoursFailure() => StaAsync.Run(async () =>
    {
        // The feed was still fetching 18:00 when the clock moved to 19:00, so it ignored the request to run; then it failed.
        var rig = new Rig(17);
        rig.LiveAt(Hour(17));
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(17);
        rig.LiveAt(Hour(19));
        await rig.Says(Loading);
        int runs = rig.FeedRuns;
        rig.Feed(FeedState.Retrying, askedFor: Hour(18));
        Assert.Equal(runs + 1, rig.FeedRuns);   // asked again, for 19:00
        Assert.Equal(Hour(17), rig.Temperature.Map!.ValidUtc);
        Assert.Equal(Loading, rig.Temperature.Message);

        // A feed that fails before it reads the time again must not be asked for ever: the second time is a failure.
        rig.Feed(FeedState.Retrying, askedFor: Hour(18));
        Assert.Equal(runs + 1, rig.FeedRuns);
        Assert.Equal("No temperature map for 19:00 UTC. Still trying.", rig.Temperature.Message);
    });

    [Fact]
    public void TheDailyLimitRemovesTheOldMapAndSaysPausedUntilItIsLifted() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        rig.LimitReached = true;
        rig.LiveAt(Hour(19).AddMinutes(11));
        rig.Feed(FeedState.Paused);
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);   // this hour is saved, so nothing is missing
        Assert.Null(rig.Temperature.Message);

        rig.LiveAt(Hour(20));
        await rig.Says(Paused);
        Assert.Null(rig.Temperature.Map);
        rig.Feed(FeedState.Paused);
        Assert.Equal(Paused, rig.Temperature.Message);

        int runs = rig.FeedRuns;
        rig.LimitReached = false;   // midnight, or a higher limit
        rig.LiveAt(Hour(20).AddSeconds(1));
        Assert.Equal(Loading, rig.Temperature.Message);
        Assert.Equal(runs + 1, rig.FeedRuns);
    });

    [Fact]
    public void TheLimitReachedWhileLoadingSaysPaused() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Settled();
        Assert.Equal(Loading, rig.Temperature.Message);
        rig.LimitReached = true;
        rig.LiveAt(Hour(19).AddMinutes(11));
        Assert.Equal(Paused, rig.Temperature.Message);
    });

    [Fact]
    public void ALateMapNeverReplacesTheHourWantedNorComesBackAfterSwitchingOff() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19, 20);
        var held = rig.Hold(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Started(1);
        rig.LiveAt(Hour(20));
        Assert.Equal(2, rig.Controller.PendingReads);   // 20:00 waits for the read of 19:00 to end
        held.SetResult();
        await rig.Settled();
        Assert.Equal(Hour(20), rig.Temperature.Map!.ValidUtc);
        Assert.Null(rig.Temperature.Message);

        rig.Arrives(21);   // fetched ahead: the hour wanted is on the globe, so nothing is nearer
        await rig.Settled();
        Assert.Equal(Hour(20), rig.Temperature.Map!.ValidUtc);

        rig.Stored[Hour(22)] = TemperatureTestMaps.Map(22);
        var again = rig.Hold(22);
        rig.LiveAt(Hour(22));
        await rig.Settled(held: 1);
        rig.Vm.Layers.ShowTemperature = false;
        again.SetResult();
        rig.Arrives(22);
        await rig.Settled();
        Assert.Null(rig.Temperature.Map);
        Assert.Null(rig.Temperature.Message);
        Assert.False(rig.Temperature.IsLoading);
    });

    [Fact]
    public void AReplayThatOutrunsItsDownloadsKeepsMovingForward() => StaAsync.Run(async () =>
    {
        var rig = new Rig(0);
        rig.Vm.Timeline.ReplayAt(Hour(0));
        rig.Vm.Timeline.Speed = 3600;
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(0);
        rig.Vm.Tick();
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);

        // One hour a second, and a feed that takes 3 seconds for the hour shown when it starts.
        var seen = new List<int> { 0 };
        int fetching = -1;
        for (int second = 1; second <= 18; second++)
        {
            if (second % 3 == 1) fetching = rig.Controller.FeedDisplayTime().Hour + 1;
            rig.Clock.UtcNow = rig.Clock.UtcNow.AddSeconds(1);
            rig.Vm.Tick();
            Assert.Equal(Hour(second), rig.Vm.DisplayTimeUtc);
            if (second % 3 == 0) rig.Arrives(fetching);   // two hours behind the clock by now
            await rig.Settled();
            var map = rig.Temperature.Map;
            Assert.NotNull(map);
            Assert.Equal($"Air 2 m above ground, 15 Dec {map.ValidUtc:HH:mm} UTC", rig.Temperature.Detail);
            Assert.True(map.ValidUtc < rig.Vm.DisplayTimeUtc);
            Assert.Equal(Loading, rig.Temperature.Message);
            Assert.True(rig.Temperature.IsLoading);
            seen.Add(map.ValidUtc.Hour);
        }
        Assert.Equal([0, 0, 0, 1, 1, 1, 4, 4, 4, 7, 7, 7, 10, 10, 10, 13, 13, 13, 16], seen);

        rig.Vm.Timeline.TogglePlayCommand.Execute(null);   // paused: the hour wanted catches up
        rig.Arrives(18);
        await rig.Settled();
        Assert.Equal("Air 2 m above ground, 15 Dec 18:00 UTC", rig.Temperature.Detail);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void AfterAJumpAFarAwayMapDoesNotFlashUp() => StaAsync.Run(async () =>
    {
        var rig = new Rig(2, 19, 20);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        var (old, now) = (rig.Hold(2), rig.Hold(20));
        rig.Vm.Timeline.ReplayAt(Hour(2));
        await rig.Settled(held: 1);
        rig.Clock.UtcNow = Hour(20);
        rig.Vm.Timeline.GoLiveCommand.Execute(null);
        await rig.Settled(held: 2);
        int reads = rig.Reads.Count;
        old.SetResult();   // read only now, and 18 hours off: 19:00 is nearer to 20:00
        await rig.Started(reads + 1);
        await rig.Settled(held: 1);
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        rig.Arrives(3);
        await rig.Settled(held: 1);
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        now.SetResult();
        await rig.Shows(20);
    });

    [Fact]
    public void ALateMapDoesNotComeBackAfterTheHourHasFailed() => StaAsync.Run(async () =>
    {
        var rig = new Rig(17);
        rig.LiveAt(Hour(17));
        var held = rig.Hold(17);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Started(1);
        rig.LiveAt(Hour(19));
        rig.Feed(FeedState.Retrying);
        held.SetResult();   // 17:00 is read only now; then 19:00 proves not to be saved
        await rig.Settled();
        Assert.Equal("No temperature map for 19:00 UTC. Still trying.", rig.Temperature.Message);
        rig.Arrives(18);
        await rig.Settled();
        Assert.Null(rig.Temperature.Map);
        Assert.Equal("No temperature map for 19:00 UTC. Still trying.", rig.Temperature.Message);
    });

    [Fact]
    public void ALateMapDoesNotComeBackAfterTheDailyLimit() => StaAsync.Run(async () =>
    {
        var rig = new Rig(17);
        rig.LiveAt(Hour(17));
        var held = rig.Hold(17);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Started(1);
        rig.LimitReached = true;
        rig.LiveAt(Hour(19));
        Assert.Equal(Paused, rig.Temperature.Message);
        held.SetResult();
        rig.Arrives(18);
        await rig.Settled();
        Assert.Null(rig.Temperature.Map);
        Assert.Equal(Paused, rig.Temperature.Message);

        // Nor while the next hour is being looked for, and the card does not go back to "Loading" for it.
        var next = rig.Hold(20);
        rig.LiveAt(Hour(20));
        rig.Arrives(18);
        Assert.Equal(1, rig.Controller.PendingReads);   // 18:00 is not even read
        Assert.Null(rig.Temperature.Map);
        Assert.Equal(Paused, rig.Temperature.Message);
        next.SetResult();
        await rig.Settled();
        Assert.Equal(Paused, rig.Temperature.Message);

        // The download that reached the limit can be the very hour wanted: that one is shown.
        rig.Arrives(20);
        await rig.Settled();
        Assert.Equal(Hour(20), rig.Temperature.Map!.ValidUtc);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void BackAtTheHourOnTheGlobeNothingIsLoading() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        rig.LiveAt(Hour(20));
        await rig.Says(Loading);
        rig.Stored.Clear();   // the file cannot be read any more
        int reads = rig.Reads.Count, runs = rig.FeedRuns;
        rig.Vm.Timeline.ReplayAt(Hour(19));
        Assert.Null(rig.Temperature.Message);
        Assert.False(rig.Temperature.IsLoading);
        await rig.Settled();
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        Assert.Null(rig.Temperature.Message);
        Assert.Equal(reads, rig.Reads.Count);
        Assert.Equal(runs + 1, rig.FeedRuns);   // the hours ahead may still be wanted
    });

    [Fact]
    public void AnIdleRunIsFollowedByAnother() => StaAsync.Run(async () =>
    {
        // Switched off and on while the feed ran: it ended as "layer off" and ignored the request to run.
        var rig = new Rig();
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Settled();
        int runs = rig.FeedRuns;
        rig.Feed(FeedState.Idle);
        Assert.Equal(runs + 1, rig.FeedRuns);
        Assert.Equal(Loading, rig.Temperature.Message);
        rig.Vm.Layers.ShowTemperature = false;
        runs = rig.FeedRuns;
        rig.Feed(FeedState.Idle);
        Assert.Equal(runs, rig.FeedRuns);
    });

    [Fact]
    public void AnOkRunWithoutThisHourIsFollowedByAnotherOrReadAgain() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Settled();
        int runs = rig.FeedRuns, reads = rig.Reads.Count;

        // It worked on the hour before: sent back, once.
        rig.Feed(FeedState.Ok, askedFor: Hour(18));
        Assert.Equal((runs + 1, reads), (rig.FeedRuns, rig.Reads.Count));

        // It found this hour saved, though the first read did not: read again.
        rig.Stored[Hour(19)] = TemperatureTestMaps.Map(19);
        rig.Feed(FeedState.Ok);
        await rig.Shows(19);
        Assert.Equal(runs + 1, rig.FeedRuns);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void AMapThatArrivesWhileAnEmptyReadEndsIsShown() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        var held = rig.Hold(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Started(1);   // it found nothing, but has not said so yet
        rig.StopHolding(19);
        rig.Arrives(19);        // waits for that read
        held.SetResult();
        await rig.Settled();
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        Assert.Null(rig.Temperature.Message);
        Assert.False(rig.Temperature.IsLoading);
    });

    [Theory, InlineData(true), InlineData(false)]
    public void AFailureBeforeTheReadEndsWaitsForIt(bool saved) => StaAsync.Run(async () =>
    {
        var rig = saved ? new Rig(19) : new Rig();
        var held = rig.Hold(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Started(1);
        rig.Feed(FeedState.Retrying);
        Assert.Equal(Loading, rig.Temperature.Message);   // it may be saved after all
        held.SetResult();
        await rig.Settled();
        Assert.Equal(saved, rig.Temperature.Map is not null);
        Assert.Equal(saved ? null : "No temperature map for 19:00 UTC. Still trying.", rig.Temperature.Message);
    });

    [Fact]
    public void NothingIsWantedInTheClimateView() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        rig.Temperature.View = TemperatureView.Climate;
        Assert.False(rig.Controller.Wanted);
        Assert.Null(rig.Temperature.Map);
        Assert.Null(rig.Temperature.Message);
        rig.Temperature.View = TemperatureView.Now;
        Assert.True(rig.Controller.Wanted);
        await rig.Shows(19);
    });

    [Fact]
    public void TheFeedIsToldAtOnceWhenItIsTurnedOnAndWhenTheHourChangesNotEveryTick() => StaAsync.Run(async () =>
    {
        var rig = new Rig(19, 20);
        rig.LiveAt(Hour(19).AddMinutes(12));
        Assert.Equal(0, rig.FeedRuns);   // off
        rig.Vm.Layers.ShowTemperature = true;
        Assert.Equal(1, rig.FeedRuns);
        for (int s = 1; s <= 60; s++) rig.LiveAt(Hour(19).AddMinutes(12).AddSeconds(s));
        Assert.Equal(1, rig.FeedRuns);
        rig.LiveAt(Hour(19).AddMinutes(30));   // the nearest hour is now 20:00
        Assert.Equal(2, rig.FeedRuns);
        rig.Vm.Layers.ShowTemperature = false;
        Assert.Equal(3, rig.FeedRuns);   // that run is skipped, which turns the dot gray
        rig.LiveAt(Hour(21));
        Assert.Equal(3, rig.FeedRuns);
        await Task.CompletedTask;
    });

    [Theory, InlineData(FeedState.Ok), InlineData(FeedState.Retrying), InlineData(FeedState.Paused)]
    public void ARunThatEndsAfterSwitchingOffIsFollowedByOneThatTurnsTheDotGray(FeedState state) => StaAsync.Run(async () =>
    {
        // The scheduler ignored the request made at switching off, because the feed was running.
        var rig = new Rig(19);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        rig.Vm.Layers.ShowTemperature = false;
        int runs = rig.FeedRuns;
        rig.Feed(state);
        Assert.Equal(runs + 1, rig.FeedRuns);
        rig.Feed(FeedState.Idle);
        Assert.Equal(runs + 1, rig.FeedRuns);
        Assert.Null(rig.Temperature.Message);
    });

    [Fact]
    public void SwitchingOffTurnsTheDotGray() => StaAsync.Run(async () =>
    {
        // With the app's own scheduler: failing (the next try would be minutes away), then off.
        var clock = new TestClock(Hour(19));
        var vm = new MainViewModel(clock, new FakeSettingsStore());
        FeedScheduler? scheduler = null;
        var controller = new TemperatureController(vm, _ => null, () => scheduler?.RunSoon(TemperatureFeed.FeedName), () => false, new RecordingLog());
        var feed = new StubFeed(() => controller.Wanted ? throw new IOException("no network") : FeedRunResult.Skipped);
        scheduler = new FeedScheduler([feed], clock, new RecordingLog(), "idle");
        vm.Layers.ShowTemperature = true;
        await scheduler.TickAsync(CancellationToken.None);
        Assert.Equal(FeedState.Retrying, scheduler.Statuses[0].State);
        vm.Layers.ShowTemperature = false;
        await scheduler.TickAsync(CancellationToken.None);   // at most 5 s later in the app
        Assert.Equal(FeedState.Idle, scheduler.Statuses[0].State);
    });

    private sealed class StubFeed(Func<FeedRunResult> run) : IFeed
    {
        public string Name => TemperatureFeed.FeedName;
        public TimeSpan Interval => TimeSpan.FromMinutes(1);
        public Task<FeedRunResult> RunOnceAsync(CancellationToken ct) => Task.FromResult(run());
    }

    [Fact]
    public void PlayAndAHigherSpeedWakeTheFeedForTheHoursAhead() => StaAsync.Run(async () =>
    {
        var rig = new Rig(12);
        rig.Vm.Timeline.ReplayAt(Hour(12));
        rig.Vm.Timeline.Speed = 60;
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);
        Assert.Equal(0, rig.FeedRuns);   // off
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(12);
        int runs = rig.FeedRuns;
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);   // 3 hours ahead
        Assert.Equal(runs + 1, rig.FeedRuns);
        rig.Vm.Timeline.Speed = 600;                       // still 3
        Assert.Equal(runs + 1, rig.FeedRuns);
        rig.Vm.Timeline.Speed = 3600;                      // 10
        Assert.Equal(runs + 2, rig.FeedRuns);
        rig.Vm.Timeline.Speed = 60;                        // fewer: nothing new to fetch
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);
        Assert.Equal(runs + 2, rig.FeedRuns);
    });

    [Fact]
    public void ADragOverManySavedHoursReadsOnlyTheFirstAndTheLast() => StaAsync.Run(async () =>
    {
        var rig = new Rig([.. Enumerable.Range(0, 20)]);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(19);
        int before = rig.Reads.Count;
        var held = rig.Hold(18);
        for (int h = 18; h >= 3; h--)
        {
            rig.Vm.Timeline.ReplayAt(Hour(h));
            Assert.True(rig.Controller.PendingReads <= 2, $"{rig.Controller.PendingReads} reads");
        }
        await rig.Started(before + 1);
        held.SetResult();
        await rig.Shows(3);
        await rig.Settled();
        Assert.Equal([Hour(18), Hour(3)], rig.Reads.Skip(before).Select(r => r.Hour));
        Assert.Null(rig.Temperature.Message);
        Assert.False(rig.Temperature.IsLoading);
    });

    [Fact]
    public void AMapThatArrivesDoesNotPushOutTheHourWantedWaitingToBeRead() => StaAsync.Run(async () =>
    {
        var rig = new Rig(17, 18, 19);
        rig.LiveAt(Hour(17));
        var held = rig.Hold(17);
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Started(1);
        rig.LiveAt(Hour(19));        // waits
        rig.Arrives(18);             // would be better than nothing, but 19:00 is what is wanted
        Assert.Equal(2, rig.Controller.PendingReads);
        held.SetResult();
        await rig.Settled();
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        Assert.Equal([Hour(17), Hour(19)], rig.Reads.Select(r => r.Hour));
    });

    [Fact]
    public void AMapThatArrivesWhileItsHourIsReadIsReadAgainBeforeAFailureIsShown() => StaAsync.Run(async () =>
    {
        var rig = new Rig(18);
        rig.LiveAt(Hour(18));
        rig.Vm.Layers.ShowTemperature = true;
        await rig.Shows(18);
        var said = new List<string?>();
        rig.Temperature.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TemperatureViewModel.Message)) said.Add(rig.Temperature.Message); };
        int reads = rig.Reads.Count;
        var held = rig.Hold(19);
        rig.LiveAt(Hour(19));
        await rig.Started(reads + 1);   // it found nothing, but has not said so yet
        rig.Feed(FeedState.Retrying);
        rig.StopHolding(19);
        rig.Arrives(19);
        held.SetResult();
        await rig.Settled();
        Assert.Equal(Hour(19), rig.Temperature.Map!.ValidUtc);
        Assert.DoesNotContain(said, m => m is not null);   // no flash of "No temperature map", and the old map stayed until then
    });

    [Fact]
    public void TheFeedReadsTheDisplayTimeInUtcAndLooksAheadOnlyWhilePlaying() => StaAsync.Run(async () =>
    {
        var rig = new Rig();
        rig.Vm.Layers.ShowTemperature = true;
        Assert.Equal(0, rig.Controller.HoursAhead);
        rig.Vm.Timeline.ReplayAt(Hour(12).AddMinutes(5));
        var (time, ahead) = await Task.Run(() => (rig.Controller.FeedDisplayTime(), rig.Controller.HoursAhead));
        Assert.Equal((Hour(12).AddMinutes(5), DateTimeKind.Utc, 0), (time, time.Kind, ahead));
        Assert.Equal(Hour(12), rig.Controller.HourAskedFor);
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);
        foreach (var (speed, hours) in new[] { (1.0, 3), (60.0, 3), (600.0, 3), (3600.0, 10) })   // 10 seconds of the replay, at least 3 hours
        {
            rig.Vm.Timeline.Speed = speed;
            Assert.Equal(hours, rig.Controller.HoursAhead);
        }
        rig.Vm.Timeline.TogglePlayCommand.Execute(null);
        Assert.Equal(0, rig.Controller.HoursAhead);
    });

    [Fact]
    public void OnFromTheSavedSettingsWorksFromTheStart() => StaAsync.Run(async () =>
    {
        var vm = new MainViewModel(new TestClock(Hour(19)), new FakeSettingsStore(new AppSettings { ShowTemperature = true }));
        var controller = new TemperatureController(vm, _ => TemperatureTestMaps.Map(19), () => { }, () => false, new RecordingLog());
        Assert.True(controller.Wanted);
        await StaAsync.WaitUntil(() => vm.Temperature.Map is not null);
    });

    [Fact]
    public void AReadThatThrowsIsLoggedAndTheHourCountsAsMissing() => StaAsync.Run(async () =>
    {
        var vm = new MainViewModel(new TestClock(Hour(19)), new FakeSettingsStore());
        var log = new RecordingLog();
        var controller = new TemperatureController(vm, _ => throw new InvalidOperationException("broken"), () => { }, () => false, log);
        vm.Layers.ShowTemperature = true;
        await StaAsync.WaitUntil(() => controller.PendingReads == 0);
        Assert.Single(log.Errors);
        Assert.Equal(Loading, vm.Temperature.Message);
        controller.OnFeedStatus(new FeedStatus("Temperature", FeedState.Retrying, null, "x", 1, Hour(19)), Hour(19));
        Assert.Equal("No temperature map for 19:00 UTC. Still trying.", vm.Temperature.Message);
    });

    [Fact]
    public void FromTheOfflineSamplesTheMapArrivesThroughTheFeedAndAnotherHourFails() => StaAsync.Run(async () =>
    {
        // As App.xaml.cs wires it: store, feed, scheduler and controller, on the sample clock.
        var dir = Path.Combine(Path.GetTempPath(), "ew3d-tnow-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new TestClock(Hour(19));
            var log = new RecordingLog();
            using var http = new FeedHttp(AppInfo.UserAgent, OfflineSamples.CreateHandler(Path.Combine(AppContext.BaseDirectory, "Samples")));
            var vm = new MainViewModel(clock, new FakeSettingsStore());
            var store = new TemperatureStore(dir, clock, log);
            FeedScheduler? scheduler = null;
            var controller = new TemperatureController(vm, store.TryGet, () => scheduler?.RunSoon(TemperatureFeed.FeedName), () => false, log);
            var feed = new TemperatureFeed(http, store, clock, () => controller.Wanted, () => false, controller.FeedDisplayTime, () => controller.HoursAhead, log);
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            feed.MapReady += (_, hour) => ui.BeginInvoke(() => controller.OnMapReady(hour));
            scheduler = new FeedScheduler([feed], clock, log, "idle");
            scheduler.StatusChanged += (_, s) => { var asked = controller.HourAskedFor; ui.BeginInvoke(() => controller.OnFeedStatus(s, asked)); };

            vm.Layers.ShowTemperature = true;
            await scheduler.TickAsync(CancellationToken.None);
            await StaAsync.WaitUntil(() => vm.Temperature.Map is not null);
            Assert.Equal("Air 2 m above ground, 15 Dec 19:00 UTC", vm.Temperature.Detail);

            clock.UtcNow = Hour(20);
            vm.Tick();   // the hour changed, so the feed is due at once, not after its minute
            await scheduler.TickAsync(CancellationToken.None);
            await StaAsync.WaitUntil(() => vm.Temperature.Message == "No temperature map for 20:00 UTC. Still trying.");
            Assert.Null(vm.Temperature.Map);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    });
}
