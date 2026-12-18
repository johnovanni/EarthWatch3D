using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using AstroCore.Earth;
using EarthWatch3D.App.Controllers;
using EarthWatch3D.App.Diagnostics;
using EarthWatch3D.App.Layers;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Feeds.Nws;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using EarthWatch3D.Core.Storage;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Earth;
using GlobeCore.Feeds;
using GlobeCore.Geo;
using GlobeCore.Imaging;
using GlobeCore.Regions;
using GlobeCore.Storage;
using GlobeCore.Wpf.Layers;
using HelixToolkit.Wpf;
using Path = System.Windows.Shapes.Path;

namespace EarthWatch3D.Tests;

/// <summary>The LayerHost and layers that SceneController builds, in the order that keeps today's drawing order.</summary>
[Collection(ViewTests.Name)]
public class LayerWiringTests
{
    private static readonly DateTime T0 = new(2026, 11, 11, 20, 0, 0, DateTimeKind.Utc);

    private sealed record Rig(SceneController Scene, MainViewModel Vm, HelixViewport3D Viewport, Canvas Overlay, CurrentBoundaries Boundaries);

    // The bundled boundary set with the app's rules, parsed once (the countries file is 3 MB).
    private static readonly Lazy<BoundarySet> BundledBorders = new(() =>
    {
        using var s = System.IO.File.OpenRead(System.IO.Path.Combine(AppContext.BaseDirectory, "data", "boundary-rules.json"));
        return NaturalEarthBoundaries.LoadBundled(BoundaryRules.Parse(s));
    });

    /// <summary>
    /// A SceneController in a window that is never shown (laid out by hand at 800x600, the camera facing 0°N 0°E, where
    /// an M6 quake is), not started.
    /// </summary>
    private static Rig NewScene()
    {
        var clock = new TestClock(T0);
        var vm = new MainViewModel(clock, new FakeSettingsStore());
        var store = new EventStore(clock);
        store.UpsertEarthquakes([new Earthquake("q1", T0.AddHours(-1), new GeoPosition(0, 0), "M6", null, 6.0, 10, "", T0)]);
        var paths = new AppPaths(new AppDataRoot(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ew3d-wiring-" + Guid.NewGuid().ToString("N"))));
        var zones = new ZoneCache(new FeedHttp(AppInfo.UserAgent, new SampleHttpHandler()), paths, clock, new RecordingLog());
        var lightning = new LiveLightningSource(new LightningBuffer(10), () => false);
        var viewport = new HelixViewport3D
        {
            Camera = new PerspectiveCamera(new Point3D(3, 0, 0), new Vector3D(-3, 0, 0), new Vector3D(0, 0, 1), 45),
        };
        var overlay = new Canvas();
        var card = new Border();
        var grid = new Grid { Children = { viewport, card, overlay } };
        var window = new Window { Content = grid };
        grid.Measure(new Size(800, 600));
        grid.Arrange(new Rect(0, 0, 800, 600));
        var boundaries = new CurrentBoundaries(BundledBorders.Value);
        var scene = new SceneController(viewport, overlay, card, vm, window, store, zones, lightning, new ViewState(),
                                        Task.FromResult(boundaries), new RecordingLog());
        return new Rig(scene, vm, viewport, overlay, boundaries);
    }

    /// <summary>
    /// <see cref="NewScene"/>, started on a small base image as OnLoaded does after decoding;
    /// <paramref name="beforeStart"/> runs first.
    /// </summary>
    private static async Task<Rig> StartAsync(Action<Rig>? beforeStart = null)
    {
        var rig = NewScene();
        beforeStart?.Invoke(rig);
        var scene = rig.Scene;
        const int w = 64, h = 32;
        var baseImage = Bgra32Image.Create(w, h);
        Array.Fill(baseImage.Pixels, (byte)200);
        var lineImage = Bgra32Image.Create(w, h);
        for (int x = 0; x < w; x++) lineImage.Pixels[(h / 2 * w + x) * 4 + 3] = 255;   // one opaque row: the "coastline"
        await scene.StartHostAsync(baseImage, SparseOverlay.FromImage(lineImage), rig.Boundaries.Set);
        await StaAsync.WaitUntil(() => !SnapshotDiagnostic.IsBusy(scene));
        return rig;
    }

    private static string Kind(GlobeLayer l) => l switch
    {
        CloudsImageLayer c => c.Pass.ToString(),
        AreasImageLayer a => a.Pass.ToString(),
        LinesImageLayer li => li.Pass.ToString(),
        TemperatureLayer t => t.Pass.ToString(),
        SceneLayer => "scene",
        OverlayLayer => "overlay",
        _ => "?",
    };

    [Fact]
    public void LayersAndOrdersAsDocumented() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var host = rig.Scene.Host!;

        var described = host.Layers.Select(l => (l.GetType().Name, Kind(l), l.ZOrder)).ToList();
        Assert.Equal(
        [
            (nameof(CloudsImageLayer), "Surface", 10),
            (nameof(LinesImageLayer), "AboveNight", 10),
            (nameof(TemperatureLayer), "Surface", 15),
            (nameof(AreasImageLayer), "Surface", 20),
            (nameof(EventsSceneLayer), "scene", 100),
            (nameof(LightningSceneLayer), "scene", 110),
            (nameof(SunMoonSceneLayer), "scene", 120),
            (nameof(VolcanoOverlayLayer), "overlay", 190),
            (nameof(EventLabelsOverlayLayer), "overlay", 200),
            (nameof(SunMoonOverlayLayer), "overlay", 210),
        ], described);
        Assert.Equal([nameof(TemperatureLayer), nameof(EventsSceneLayer), nameof(SunMoonSceneLayer), nameof(VolcanoOverlayLayer)],
            host.Layers.Where(l => l is IPickable).Select(l => l.GetType().Name));

        // What the lines layer blends carries the same pass and order (coastlines are on by default).
        var lines = Assert.IsAssignableFrom<IImageLayer>(host.Layers.OfType<LinesImageLayer>().Single().Current);
        Assert.Equal((ImagePass.AboveNight, 10), (lines.Pass, lines.Order));

        // WPF draws 3D content in child order, which matters for the transparent pixels: the globe, then the events,
        // the lightning and the Sun/Moon markers, as SceneController added them before the split.
        var children = rig.Viewport.Children.ToList();
        var scenes = host.Layers.OfType<SceneLayer>().ToList();
        int globe = children.FindIndex(c => c is ModelVisual3D { Content: GeometryModel3D });
        Assert.True(globe >= 0, "the globe is in the viewport");
        Assert.Equal(scenes.Select(s => (Visual3D)s.Root), children.Skip(globe + 1));
        Assert.Equal(4, host.Layers.OfType<LightningSceneLayer>().Single().Root.Children.OfType<PointsVisual3D>().Count());
        Assert.Equal(2, host.Layers.OfType<SunMoonSceneLayer>().Single().Root.Children.OfType<BillboardVisual3D>().Count());

        // The overlay canvas: the Sun/Moon icons, arrows and labels come first; event labels are added after them, the
        // first time they are drawn (one frame here).
        host.RenderFrame();
        Assert.Equal([typeof(Ellipse), typeof(Path), typeof(TextBlock), typeof(Canvas), typeof(Path), typeof(TextBlock), typeof(TextBlock)],
            rig.Overlay.Children.Cast<UIElement>().Select(e => e.GetType()));
        var label = (TextBlock)rig.Overlay.Children[6];
        Assert.Equal(("M6.0", Visibility.Visible), (label.Text, label.Visibility));
        host.Dispose();
    });

    [Fact]
    public void TogglingLayerVisibilityFollowsViewModel() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var host = rig.Scene.Host!;
        var lines = host.Layers.OfType<LinesImageLayer>().Single();
        Assert.True(lines.ShowCoastlines);
        Assert.False(lines.ShowPlates);
        Assert.NotNull(lines.Current);
        int composes = 0;
        host.Composed += (_, _) => composes++;

        rig.Vm.Layers.ShowCoastlines = false;

        Assert.False(lines.ShowCoastlines);
        await StaAsync.WaitUntil(() => host.IsComposeIdle);
        await Task.Delay(400);   // longer than the 250 ms throttle: no trailing compose follows
        Assert.True(host.IsComposeIdle);
        Assert.Equal(1, composes);
        Assert.Null(lines.Current);   // neither coastlines nor plates
        host.Dispose();
    });

    [Fact]
    public void SwapRebuildsLinesLayer() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var host = rig.Scene.Host!;
        var lines = host.Layers.OfType<LinesImageLayer>().Single();
        var old = rig.Boundaries.Set;
        Assert.Same(old, lines.Borders);
        Assert.Equal(BoundariesTests.BundledLegend, rig.Vm.Layers.BoundariesLegend);
        var before = lines.Current;
        Assert.NotNull(before);
        int composes = 0;
        host.Composed += (_, _) => composes++;

        // A newer edition with one more line, along 10°N from 0° to 60°E. The feed swaps it in on its own thread.
        var next = old with
        {
            Edition = "Natural Earth 9.9.9 (2030-01-01)", Tag = "v9.9.9",
            Lines = [.. old.Lines, new GeoLine([new GeoPosition(10, 0), new GeoPosition(10, 30), new GeoPosition(10, 60)])],
        };
        await Task.Run(() => rig.Boundaries.Swap(next));

        // The lines are rasterized again off the UI thread, then the globe is recomposed with them.
        await StaAsync.WaitUntil(() => lines.Borders == next && composes > 0 && host.IsComposeIdle, 15_000);
        Assert.NotSame(before, lines.Current);
        var coast = NaturalEarthLines.Coastlines();
        int w = lines.CoastAndBorders.Width, h = lines.CoastAndBorders.Height;
        var expected = LinesImageLayer.RasterizeCoastAndBorders(coast, NaturalEarthLines.LandBoundaries(next), w, h);
        var withoutTheNewLine = LinesImageLayer.RasterizeCoastAndBorders(coast, NaturalEarthLines.LandBoundaries(old), w, h);
        Assert.Equal(expected.Count, lines.CoastAndBorders.Count);
        Assert.True(expected.Count > withoutTheNewLine.Count, "the new line is drawn");
        Assert.Equal("Borders: Natural Earth 9.9.9 (2030-01-01); Crimea shown as part of Ukraine (UN General Assembly resolution 68/262)",
            rig.Vm.Layers.BoundariesLegend);

        // Hidden, a swap still rebuilds (so showing it again is current) but needs no compose.
        rig.Vm.Layers.ShowCoastlines = false;
        await StaAsync.WaitUntil(() => host.IsComposeIdle);
        await Task.Delay(400);
        composes = 0;
        await Task.Run(() => rig.Boundaries.Swap(old));
        await StaAsync.WaitUntil(() => lines.Borders == old, 15_000);
        await Task.Delay(400);
        Assert.Equal(0, composes);
        host.Dispose();
    });

    // ---------------------------------------------------------------- Temperature

    // 10 °C everywhere, so a pixel nothing else is drawn on is this one color.
    private static readonly ScalarGrid TenDegrees = new(4, 3, 90, -90, 0, 90, [.. Enumerable.Repeat(10f, 12)]);

    private static (int B, int G, int R) Pixel(Bgra32Image image, int x, int y)
    {
        int p = (y * image.Width + x) * 4;
        return (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2]);
    }

    private static (int B, int G, int R) Color(ColorScale scale, double value)
    {
        uint c = scale.Argb(value);
        return ((byte)c, (byte)(c >> 8), (byte)(c >> 16));
    }

    private static Task Settled(LayerHost host) => StaAsync.WaitUntil(() => host.IsComposeIdle, 15_000);

    [Fact]
    public void TemperatureHidesCloudsAndNightAndDarkensLinesUntilItIsOff() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var (host, vm) = (rig.Scene.Host!, rig.Vm);
        var clouds = host.Layers.OfType<CloudsImageLayer>().Single();
        var lines = host.Layers.OfType<LinesImageLayer>().Single();
        var temperature = host.Layers.OfType<TemperatureLayer>().Single();
        vm.Layers.ShowClouds = true;
        vm.Display.NightStrength = 0.85;
        vm.Display.ShowTerminator = true;
        await Settled(host);
        Assert.Equal((true, false, false), (clouds.IsVisible, lines.DarkLines, temperature.IsVisible));
        var before = (byte[])host.ComposedImage.Pixels.Clone();
        Assert.NotEqual((200, 200, 200), Pixel(host.ComposedImage, 0, 8));   // night, or the test proves nothing

        // On, with no map yet: the plain globe, not shaded, with dark lines.
        vm.Temperature.IsOn = true;
        await Settled(host);
        Assert.Equal((false, true, true), (clouds.IsVisible, lines.DarkLines, temperature.IsVisible));
        Assert.Equal((0.0, false), (host.Illumination!.NightStrength, host.Illumination.DrawTerminator));
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64; x++)
                Assert.Equal(y == 16 ? Over(40, (200, 200, 200)) : (200, 200, 200), Pixel(host.ComposedImage, x, y));

        // A map arrives: every pixel is its color, and the line is dark over it.
        temperature.Show(TenDegrees, ColorScale.Now, true, (_, _) => "");
        await Settled(host);
        var color = Color(ColorScale.Now, 10);
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64; x++)
                Assert.Equal(y == 16 ? Over(40, color) : color, Pixel(host.ComposedImage, x, y));

        // The user's settings are kept, and changing them now changes nothing on the globe.
        Assert.Equal((true, 0.85, true), (vm.Layers.ShowClouds, vm.Display.NightStrength, vm.Display.ShowTerminator));
        vm.Layers.ShowClouds = false;
        vm.Layers.ShowClouds = true;
        vm.Display.NightStrength = 0.4;
        vm.Display.ShowTerminator = false;
        await Settled(host);
        Assert.False(clouds.IsVisible);
        Assert.Equal((0.0, false), (host.Illumination!.NightStrength, host.Illumination.DrawTerminator));
        Assert.Equal(color, Pixel(host.ComposedImage, 0, 8));

        // Off: the settings as they are now; then as they were, which gives exactly the globe from before.
        vm.Temperature.IsOn = false;
        await Settled(host);
        Assert.Equal((true, false, false), (clouds.IsVisible, lines.DarkLines, temperature.IsVisible));
        Assert.Equal((0.4, false), (host.Illumination!.NightStrength, host.Illumination.DrawTerminator));
        vm.Display.NightStrength = 0.85;
        vm.Display.ShowTerminator = true;
        await Settled(host);
        Assert.Equal(before, host.ComposedImage.Pixels);
        host.Dispose();

        static (int, int, int) Over(int line, (int B, int G, int R) c)
        {
            const double a = 200 / 255.0;
            int Mix(int under) => (int)Math.Round(line * a + under * (1 - a), MidpointRounding.AwayFromZero);
            return (Mix(c.B), Mix(c.G), Mix(c.R));
        }
    });

    [Fact]
    public void TemperatureOnBeforeTheGlobeLoadsIsThereFromTheFirstCompose() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r => { r.Vm.Temperature.IsOn = true; r.Vm.Layers.ShowClouds = true; });
        var host = rig.Scene.Host!;
        Assert.False(host.Layers.OfType<CloudsImageLayer>().Single().IsVisible);
        Assert.True(host.Layers.OfType<LinesImageLayer>().Single().DarkLines);
        Assert.True(host.Layers.OfType<TemperatureLayer>().Single().IsVisible);
        Assert.Equal((0.0, false), (host.Illumination!.NightStrength, host.Illumination.DrawTerminator));
        host.Dispose();
    });

    [Fact]
    public void TheMapOfTheViewModelIsOnTheGlobeEvenOneThatCameBeforeTheGlobeLoaded() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r => { r.Vm.Layers.ShowTemperature = true; r.Vm.Temperature.Map = new TemperatureMap(T0, T0.AddHours(-8), TenDegrees); });
        var (host, vm) = (rig.Scene.Host!, rig.Vm);
        Assert.Equal(Color(ColorScale.Now, 10), Pixel(host.ComposedImage, 0, 8));
        Assert.Equal("50 °F (10 °C) · 12.1°N 0.0°E", host.Pick(new Point(400, 200), hover: true)?.Tooltip);

        vm.Temperature.Map = new TemperatureMap(T0.AddHours(1), T0.AddHours(-8), new ScalarGrid(4, 3, 90, -90, 0, 90, [.. Enumerable.Repeat(30f, 12)]));
        await Settled(host);
        Assert.Equal(Color(ColorScale.Now, 30), Pixel(host.ComposedImage, 0, 8));

        vm.Temperature.Map = null;   // no map for the hour: the plain globe, never the old colors
        await Settled(host);
        Assert.Equal((200, 200, 200), Pixel(host.ComposedImage, 0, 8));
        Assert.Null(host.Pick(new Point(400, 200), hover: true));

        // The snapshot waits for a map that is on its way.
        Assert.False(SnapshotDiagnostic.IsBusy(rig.Scene));
        vm.Temperature.IsLoading = true;
        Assert.True(SnapshotDiagnostic.IsBusy(rig.Scene));
        host.Dispose();
    });

    [Fact]
    public void EventSunAndMoonLabelsHaveAPlateOnlyWhileTemperatureIsOn() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var host = rig.Scene.Host!;
        host.RenderFrame();
        var label = rig.Overlay.Children.OfType<TextBlock>().Single(t => t.Text == "M6.0");
        var others = rig.Overlay.Children.OfType<TextBlock>().Where(t => t != label).ToList();   // the Sun's and Moon's
        Assert.Equal(2, others.Count);
        Assert.Null(label.Background);
        Assert.All(others, t => Assert.Null(t.Background));

        rig.Vm.Temperature.IsOn = true;
        host.RenderFrame();
        Assert.NotNull(label.Background);
        Assert.All(others, t => Assert.Same(label.Background, t.Background));
        rig.Vm.Temperature.IsOn = false;
        host.RenderFrame();
        Assert.All(others, t => Assert.Equal((null, SunMoonOverlay.LabelWidth, default(Thickness)), (t.Background, t.Width, t.Padding)));
        Assert.Equal(DependencyProperty.UnsetValue, label.ReadLocalValue(TextBlock.BackgroundProperty));
        Assert.Equal(DependencyProperty.UnsetValue, label.ReadLocalValue(TextBlock.PaddingProperty));
        Assert.Equal(DependencyProperty.UnsetValue, label.ReadLocalValue(FrameworkElement.MarginProperty));
        host.Dispose();

        // On from the start (saved on).
        var saved = await StartAsync(r => r.Vm.Temperature.IsOn = true);
        saved.Scene.Host!.RenderFrame();
        Assert.All(saved.Overlay.Children.OfType<TextBlock>(), t => Assert.NotNull(t.Background));
        saved.Scene.Host!.Dispose();
    });

    [Fact]
    public void VolcanoesFollowTheirSwitchClimateAndTemperature() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var (host, vm) = (rig.Scene.Host!, rig.Vm);
        var volcanoes = host.Layers.OfType<VolcanoOverlayLayer>().Single();
        Assert.False(volcanoes.IsVisible);   // off by default
        vm.Layers.ShowVolcanoes = true;
        Assert.True(volcanoes.IsVisible);
        vm.Temperature.IsOn = true;
        Assert.True(volcanoes.OverTemperature);
        OpenClimate(vm);
        Assert.False(volcanoes.IsVisible);
        vm.Temperature.View = TemperatureView.Now;
        Assert.True(volcanoes.IsVisible);
        vm.Temperature.IsOn = false;
        Assert.False(volcanoes.OverTemperature);
        vm.Layers.ShowVolcanoes = false;
        Assert.False(volcanoes.IsVisible);
        host.Dispose();
    });

    [Fact]
    public void MarksHaveADarkEdgeOnlyWhileTemperatureIsOn() => StaAsync.Run(async () =>
    {
        foreach (bool fromTheStart in new[] { false, true })
        {
            var rig = await StartAsync(r => r.Vm.Temperature.IsOn = fromTheStart);
            var host = rig.Scene.Host!;
            var (events, lightning) = (host.Layers.OfType<EventsSceneLayer>().Single(), host.Layers.OfType<LightningSceneLayer>().Single());
            Assert.Equal((fromTheStart, fromTheStart), (events.OverTemperature, lightning.OverTemperature));
            rig.Vm.Temperature.IsOn = !fromTheStart;
            Assert.Equal((!fromTheStart, !fromTheStart), (events.OverTemperature, lightning.OverTemperature));
            Assert.True(host.IsSceneDirty);   // drawn on the next frame
            host.Dispose();
        }
    });

    // ---------------------------------------------------------------- the reading under a resting pointer

    private static TemperatureMap MapOf(int hour, float celsius) =>
        new(T0.AddHours(hour), T0.AddHours(-8), new ScalarGrid(4, 3, 90, -90, 0, 90, [.. Enumerable.Repeat(celsius, 12)]));

    /// <summary>The scene with the hover tip as LayerHost leaves it after the mouse has come to rest somewhere.</summary>
    private sealed class TipRig
    {
        public Rig Rig { get; }
        public LayerHost Host { get; }
        public bool IsOpen { get; set; }
        public object? Content { get => Host.HoverTip.Content; set => Host.HoverTip.Content = value; }
        public TemperatureViewModel Temperature => Rig.Vm.Temperature;

        private TipRig(Rig rig) => (Rig, Host) = (rig, rig.Scene.Host!);

        public static async Task<TipRig> StartAsync(bool overAMap) => new(await LayerWiringTests.StartAsync(r =>
        {
            if (overAMap) (r.Vm.Temperature.IsOn, r.Vm.Temperature.Map) = (true, MapOf(0, 10));
        }));

        public void Rest(Point at)
        {
            Rig.Scene.Hover = new(() => at, () => IsOpen, () => IsOpen = false);
            Content = Host.Pick(at, hover: true)?.Tooltip;
            IsOpen = Content is not null;
        }
    }

    [Fact]
    public void TheReadingUnderARestingPointerChangesWithTheColors() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: true);
        t.Rest(new(400, 200));
        Assert.Equal("50 °F (10 °C) · 12.1°N 0.0°E", t.Content);

        // At no moment does the number belong to another map than the colors.
        var seen = new List<(object? Content, (int, int, int) Color)>();
        t.Host.Composed += (_, _) => seen.Add((t.Content, Pixel(t.Host.ComposedImage, 0, 8)));
        t.Temperature.Map = MapOf(1, 30);
        Assert.Equal("50 °F (10 °C) · 12.1°N 0.0°E", t.Content);
        await Settled(t.Host);
        Assert.Equal(("86 °F (30 °C) · 12.1°N 0.0°E", Color(ColorScale.Now, 30)), seen[^1]);
        Assert.True(t.IsOpen);

        t.Temperature.Map = null;   // the fetch failed: no map, so no reading
        await Settled(t.Host);
        Assert.False(t.IsOpen);

        t.Temperature.Map = MapOf(2, 20);   // it does not open by itself
        await Settled(t.Host);
        Assert.False(t.IsOpen);
        t.Host.Dispose();
    });

    [Fact]
    public void SwitchingTemperatureOffClosesItsReading() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: true);
        t.Rest(new(400, 200));
        t.Temperature.IsOn = false;
        await Settled(t.Host);
        Assert.False(t.IsOpen);
        t.Host.Dispose();
    });

    [Fact]
    public void AnEventsTipUnderTheRestingPointerStays() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: true);
        t.Rest(new(400, 300));   // the quake
        var content = Assert.IsType<string>(t.Content);
        Assert.StartsWith("M6.0", content);
        int changes = 0;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ToolTip))
            .AddValueChanged(t.Host.HoverTip, (_, _) => changes++);
        foreach (var map in new[] { MapOf(1, 30), null })
        {
            t.Temperature.Map = map;
            await Settled(t.Host);
            Assert.Equal((content, true, 0), (t.Content, t.IsOpen, changes));
        }
        t.Host.Dispose();
    });

    [Fact]
    public void WithTemperatureOffAComposeLeavesTheTipAlone() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: false);
        t.Rest(new(2, 2));
        (t.Content, t.IsOpen) = ("anything", true);
        await t.Host.RecomposeNowAsync();
        Assert.IsType<PerspectiveCamera>(t.Rig.Viewport.Camera).Position = new(2.5, 0, 0);
        t.Host.RenderFrame();
        Assert.Equal(("anything", true), (t.Content, t.IsOpen));
        t.Host.Dispose();
    });

    [Fact]
    public void TheReadingFollowsTheGlobeTurningUnderARestingPointer() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: true);
        t.Rest(new(400, 200));
        Assert.Equal("50 °F (10 °C) · 12.1°N 0.0°E", t.Content);
        t.Rig.Scene.LookAt(new GeoPosition(0, 90));
        t.Host.RenderFrame();
        Assert.Equal("50 °F (10 °C) · 12.1°N 90.0°E", t.Content);
        t.Host.Dispose();
    });

    [Fact]
    public void AlertAreasAreDrawnOverTheTemperature() => StaAsync.Run(async () =>
    {
        // A warning over 20-60°N, 20-80°E.
        var area = new GeoPolygon([[new(20, 20), new(20, 80), new(60, 80), new(60, 20), new(20, 20)]]);
        var rig = await StartAsync(r =>
        {
            r.Vm.Temperature.IsOn = true;
            r.Scene.Store.UpsertAlerts([new WeatherAlert("a1", T0.AddHours(-1), new GeoPosition(40, 50), "Tornado Warning", null,
                "Tornado Warning", "Extreme", T0.AddHours(-1), T0.AddHours(1), null, [area], [], "")]);
        });
        var host = rig.Scene.Host!;
        host.Layers.OfType<TemperatureLayer>().Single().Show(TenDegrees, ColorScale.Now, true, (_, _) => "");
        var areas = host.Layers.OfType<AreasImageLayer>().Single();
        await StaAsync.WaitUntil(() => areas.AreasDisplayed && host.IsComposeIdle, 15_000);

        // Row 8 is 42°N: what is on the globe is the temperature with the areas image blended over it, untouched outside.
        var expected = new byte[64 * 4];
        new ScalarGridImageLayer(TenDegrees, ColorScale.Now, true, 64, 32, 15).BlendRow(8, expected);
        areas.Current!.BlendRow(8, expected);
        Assert.Equal(expected, host.ComposedImage.Pixels.AsSpan(8 * 64 * 4, 64 * 4).ToArray());
        Assert.NotEqual(Color(ColorScale.Now, 10), Pixel(host.ComposedImage, 40, 8));   // 48°E, inside
        Assert.Equal(Color(ColorScale.Now, 10), Pixel(host.ComposedImage, 10, 8));
        host.Dispose();
    });

    [Fact]
    public void AnEventUnderTheMouseWinsAndAClickBesideItFindsNothing() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r => r.Vm.Temperature.IsOn = true);
        var host = rig.Scene.Host!;
        host.Layers.OfType<TemperatureLayer>().Single().Show(TenDegrees, ColorScale.Now, true, (v, _) => TemperatureText.Reading(v));
        await Settled(host);
        Point quake = new(400, 300), beside = new(400, 200), sky = new(2, 2);

        Assert.Equal(EventsSceneLayer.LayerId, host.Pick(quake, hover: true)?.LayerId);
        Assert.Equal(EventsSceneLayer.LayerId, host.Pick(quake, hover: false)?.LayerId);
        Assert.Equal("50 °F (10 °C)", host.Pick(beside, hover: true)?.Tooltip);
        Assert.Null(host.Pick(beside, hover: false));   // so the host clears the selection, as without Temperature
        Assert.Null(host.Pick(sky, hover: true));

        rig.Vm.Temperature.IsOn = false;
        Assert.Null(host.Pick(beside, hover: true));
        host.Dispose();
    });

    [Fact]
    public void PlatesKeepTheirColorsAndNewBordersAreDarkToo() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync();
        var host = rig.Scene.Host!;
        var lines = host.Layers.OfType<LinesImageLayer>().Single();
        var coast = new HashSet<int>(lines.CoastAndBorders.PixelIndices);
        rig.Vm.Layers.ShowPlates = true;
        await StaAsync.WaitUntil(() => lines.ShowPlates && host.IsComposeIdle, 15_000);
        var pale = OnWhite(lines.Current!);
        rig.Vm.Temperature.IsOn = true;
        await Settled(host);
        var dark = OnWhite(lines.Current!);
        int plates = 0;
        for (int i = 0; i < 64 * 32; i++)
        {
            var (a, b) = (Pixel(pale, i % 64, i / 64), Pixel(dark, i % 64, i / 64));
            if (coast.Contains(i)) continue;
            Assert.Equal(a, b);
            if (a != (255, 255, 255)) plates++;
        }
        Assert.True(plates > 100, $"{plates} plate pixels");

        // Borders from a newer set, while the lines are dark (and no plates, so only coastlines and borders are drawn).
        rig.Vm.Layers.ShowPlates = false;
        await Settled(host);
        var next = rig.Boundaries.Set with { Edition = "Natural Earth 9.9.9 (2030-01-01)", Tag = "v9.9.9" };
        await Task.Run(() => rig.Boundaries.Swap(next));
        await StaAsync.WaitUntil(() => lines.Borders == next && host.IsComposeIdle, 15_000);
        var expected = OnWhite(new SparseOverlayLayer(LinesImageLayer.Darken(lines.CoastAndBorders), ImagePass.AboveNight, 10));
        Assert.Equal(expected.Pixels, OnWhite(lines.Current!).Pixels);
        Assert.True(lines.CoastAndBorders.Count > 64, "the real coastlines");
        host.Dispose();

        static Bgra32Image OnWhite(IImageLayer layer)
        {
            var image = Bgra32Image.Create(64, 32);
            Array.Fill(image.Pixels, (byte)255);
            for (int y = 0; y < 32; y++) layer.BlendRow(y, image.Pixels.AsSpan(y * 64 * 4, 64 * 4));
            return image;
        }
    });

    // ---------------------------------------------------------------- Climate

    // NASA's own 2025 map (2° squares).
    private static ClimateYear Y2025 => ClimateTestRecords.SampleYears[2];

    private static readonly Type[] LiveLayers =
        [typeof(AreasImageLayer), typeof(EventsSceneLayer), typeof(LightningSceneLayer), typeof(SunMoonSceneLayer), typeof(VolcanoOverlayLayer),
         typeof(EventLabelsOverlayLayer), typeof(SunMoonOverlayLayer)];

    private static IEnumerable<string> ShownLayers(LayerHost host) => host.Layers.Where(l => l.IsVisible).Select(l => l.GetType().Name);

    private static void OpenClimate(MainViewModel vm)
    {
        vm.Temperature.View = TemperatureView.Climate;
        vm.Temperature.Record ??= ClimateTestRecords.Full;
    }

    // A warning over 20-60°N, 20-80°E.
    private static void AddAlert(Rig rig) => rig.Scene.Store.UpsertAlerts([new WeatherAlert("a1", T0.AddHours(-1), new GeoPosition(40, 50),
        "Tornado Warning", null, "Tornado Warning", "Extreme", T0.AddHours(-1), T0.AddHours(1), null,
        [new GeoPolygon([[new(20, 20), new(20, 80), new(60, 80), new(60, 20), new(20, 20)]])], [], "")]);

    [Theory, InlineData(false), InlineData(true)]
    public void ClimateHidesEverythingLiveAndLeavingBringsItBack(bool leaveBySwitchingOff) => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r => { AddAlert(r); r.Vm.Layers.ShowLightning = true; r.Vm.Layers.ShowClouds = true; });
        var (host, vm) = (rig.Scene.Host!, rig.Vm);
        var areas = host.Layers.OfType<AreasImageLayer>().Single();
        await StaAsync.WaitUntil(() => areas.AreasDisplayed && host.IsComposeIdle, 15_000);
        var offImage = (byte[])host.ComposedImage.Pixels.Clone();
        if (!leaveBySwitchingOff) vm.Layers.ShowTemperature = true;
        await Settled(host);
        var before = (byte[])host.ComposedImage.Pixels.Clone();
        var shownBefore = ShownLayers(host).ToList();
        vm.Layers.ShowTemperature = true;
        host.RenderFrame();
        Assert.Contains(rig.Overlay.Children.OfType<TextBlock>(), t => t is { Text: "M6.0", Visibility: Visibility.Visible });
        Point quake = new(400, 300);

        OpenClimate(vm);
        await Settled(host);
        host.RenderFrame();
        Assert.All(LiveLayers, type => Assert.False(host.Layers.Single(l => l.GetType() == type).IsVisible, $"{type.Name} is shown"));
        Assert.Equal([nameof(LinesImageLayer), nameof(TemperatureLayer)], ShownLayers(host));
        Assert.All(rig.Overlay.Children.Cast<UIElement>(), e => Assert.NotEqual(Visibility.Visible, e.Visibility));
        // Every pixel off the one line is the year's square.
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 64; x++)
                if (y != 16)
                    Assert.Equal(Color(ColorScale.Climate, Y2025.Map.Nearest(90 - (y + 0.5) * 180 / 32, -180 + (x + 0.5) * 360 / 64)), Pixel(host.ComposedImage, x, y));
        // Nothing live can be pointed at or clicked.
        Assert.Equal(TemperatureViewModel.ClimateReading(Y2025.Map.Nearest(0, 0), Y2025, new GeoPosition(0, 0)), host.Pick(quake, hover: true)?.Tooltip);
        Assert.Null(host.Pick(quake, hover: false));

        // New data while it is open stays hidden, and the snapshot does not wait for it.
        rig.Scene.Store.UpsertEarthquakes([new Earthquake("q2", T0.AddMinutes(-1), new GeoPosition(10, 10), "M7", null, 7.0, 10, "", T0)]);
        vm.Tick();
        await Task.Delay(50);
        host.RenderFrame();
        Assert.DoesNotContain(rig.Overlay.Children.OfType<TextBlock>(), t => t.Visibility == Visibility.Visible);
        Assert.False(SnapshotDiagnostic.IsBusy(rig.Scene));
        Assert.True(SnapshotDiagnostic.AreasSettled(rig.Scene));

        if (leaveBySwitchingOff) vm.Layers.ShowTemperature = false;
        else vm.Temperature.View = TemperatureView.Now;
        host.RenderFrame();
        await StaAsync.WaitUntil(() => !SnapshotDiagnostic.IsBusy(rig.Scene) && SnapshotDiagnostic.AreasSettled(rig.Scene));
        host.RenderFrame();
        Assert.Equal(shownBefore, ShownLayers(host));
        Assert.Equal(before, host.ComposedImage.Pixels);
        Assert.Equal(leaveBySwitchingOff, before.SequenceEqual(offImage));
        Assert.Contains(rig.Overlay.Children.OfType<TextBlock>(), t => t is { Text: "M6.0", Visibility: Visibility.Visible });
        Assert.Contains(rig.Overlay.Children.OfType<TextBlock>(), t => t is { Text: "M7.0", Visibility: Visibility.Visible });
        Assert.Equal(EventsSceneLayer.LayerId, host.Pick(quake, hover: true)?.LayerId);
        host.Dispose();
    });

    [Fact]
    public void NoImageMixesTheTwoViews() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r =>
        {
            AddAlert(r);
            r.Vm.Layers.ShowTemperature = true;
            (r.Vm.Temperature.Map, r.Vm.Temperature.Record) = (MapOf(0, 10), ClimateTestRecords.Full);
        });
        var (host, vm) = (rig.Scene.Host!, rig.Vm);
        var areas = host.Layers.OfType<AreasImageLayer>().Single();
        await StaAsync.WaitUntil(() => areas.AreasDisplayed && host.IsComposeIdle);
        var now = Color(ColorScale.Now, 10);
        var seen = new List<(bool Climate, bool Areas)>();
        host.Composed += (_, _) => seen.Add((Pixel(host.ComposedImage, 0, 8) != now, areas.AreasDisplayed));

        // Longer than the host's throttle, so that the first change composes at once; and within it.
        foreach (var (climate, wait) in new[] { (true, 300), (false, 300), (true, 300), (false, 0), (true, 0), (false, 0) })
        {
            await Task.Delay(wait);
            seen.Clear();
            vm.Temperature.View = climate ? TemperatureView.Climate : TemperatureView.Now;
            await Settled(host);
            Assert.Equal([(climate, !climate)], seen);   // one image, all of the new view
        }
        host.Dispose();
    });

    [Fact]
    public void WhatTheUserSwitchesWhileInClimateCountsOnLeaving() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r => r.Vm.Layers.ShowTemperature = true);
        var (host, vm) = (rig.Scene.Host!, rig.Vm);
        var lines = host.Layers.OfType<LinesImageLayer>().Single();
        OpenClimate(vm);
        // Boundaries and plates keep working.
        vm.Layers.ShowPlates = true;
        Assert.True(lines.ShowPlates && lines.ShowCoastlines && lines.DarkLines);
        vm.Layers.ShowCoastlines = false;
        Assert.False(lines.ShowCoastlines);
        vm.Layers.ShowQuakes = false;
        await Settled(host);
        vm.Temperature.View = TemperatureView.Now;
        host.RenderFrame();
        await Settled(host);
        Assert.True(lines.ShowPlates && !lines.ShowCoastlines);
        Assert.DoesNotContain(rig.Overlay.Children.OfType<TextBlock>(), t => t is { Text: "M6.0", Visibility: Visibility.Visible });
        Assert.Null(host.Pick(new Point(400, 300), hover: true));
        host.Dispose();
    });

    [Fact]
    public void TheGlobeAndTheReadingFollowTheYear() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: true);
        OpenClimate(t.Rig.Vm);
        await Settled(t.Host);
        t.Rest(new(400, 200));
        Assert.Contains("· 2025 · 12.1°N 0.0°E", (string)t.Content!);
        t.Temperature.SelectedYear = 1944;   // no data in the test's record
        Assert.Contains("· 2025 ·", (string)t.Content!);   // the number belongs to the colors that are seen
        await Settled(t.Host);
        Assert.Equal("No data · 1944 · 12.1°N 0.0°E", t.Content);
        Assert.Equal((0x78, 0x78, 0x78), Pixel(t.Host.ComposedImage, 0, 8));

        t.Temperature.View = TemperatureView.Now;   // the hour's map comes a moment later: until then none, never the year's
        await Settled(t.Host);
        Assert.Equal(Color(ColorScale.Now, 10), Pixel(t.Host.ComposedImage, 0, 8));   // here no controller has taken the hour's map away
        Assert.Equal("50 °F (10 °C) · 12.1°N 0.0°E", t.Content);
        t.Host.Dispose();
    });

    [Fact]
    public void ClimateClosesTheTipOfAnEvent() => StaAsync.Run(async () =>
    {
        var t = await TipRig.StartAsync(overAMap: false);
        t.Rig.Vm.Layers.ShowTemperature = true;
        await Settled(t.Host);
        t.Rest(new(400, 300));   // the quake
        Assert.True(t.IsOpen);
        t.Temperature.View = TemperatureView.Climate;   // no record yet, so no map
        Assert.False(t.IsOpen);
        t.Host.Dispose();
    });

    [Fact]
    public void ClimateBeforeTheGlobeLoadsIsThereFromTheFirstCompose() => StaAsync.Run(async () =>
    {
        var rig = await StartAsync(r => { AddAlert(r); r.Vm.Layers.ShowTemperature = true; OpenClimate(r.Vm); });
        var host = rig.Scene.Host!;
        Assert.Equal([nameof(LinesImageLayer), nameof(TemperatureLayer)], ShownLayers(host));
        Assert.Equal(Color(ColorScale.Climate, Y2025.Map.Nearest(42.1875, -177.1875)), Pixel(host.ComposedImage, 0, 8));
        host.RenderFrame();
        Assert.All(rig.Overlay.Children.Cast<UIElement>(), e => Assert.NotEqual(Visibility.Visible, e.Visibility));

        // The snapshot waits for a record that is on its way.
        Assert.False(SnapshotDiagnostic.IsBusy(rig.Scene));
        rig.Vm.Temperature.IsClimateLoading = true;
        Assert.True(SnapshotDiagnostic.IsBusy(rig.Scene));
        host.Dispose();
    });

    [Fact]
    public void AFaultedFirstComposeIsNotAnUnobservedTaskException()
    {
        // A load failure (or a compose fault) faults FirstComposeDisplayed, which nothing awaits in a normal run. If it
        // went unobserved, the crash handler would show a second message after the "Globe load failed" one.
        string marker = "first compose fault " + Guid.NewGuid().ToString("N");
        int unobserved = 0;   // set on the finalizer thread
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.Flatten().InnerExceptions.Any(x => x.Message == marker)) Interlocked.Exchange(ref unobserved, 1);
        }
        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            WeakReference? task = null;
            Sta.Run(() => task = FaultFirstComposeAndClose(marker));
            // Collect until the Task is gone, not for a fixed number of tries: under a loaded parallel test run a fixed
            // budget of about one second sometimes ran out first (seen 1 run in 3). A real leak still fails at the limit.
            var limit = System.Diagnostics.Stopwatch.StartNew();
            while (task!.IsAlive && limit.Elapsed < TimeSpan.FromSeconds(15))
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                Thread.Sleep(20);
            }
            // One more round so the finalizer that would raise UnobservedTaskException has certainly run.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            Assert.False(task!.IsAlive, $"the faulted task was not collected within {limit.Elapsed.TotalSeconds:0.0} s");
            Assert.True(Volatile.Read(ref unobserved) == 0, "the fault reached TaskScheduler.UnobservedTaskException");
        }
        finally { TaskScheduler.UnobservedTaskException -= OnUnobserved; }
    }

    // Faults the scene's first-compose Task as a load failure does (OnLoaded's catch), then closes the window's scene,
    // and keeps only a weak reference, so the Task can be collected.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference FaultFirstComposeAndClose(string marker)
    {
        var scene = NewScene().Scene;
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var tcs = (TaskCompletionSource)typeof(SceneController).GetField("_firstCompose", flags)!.GetValue(scene)!;
        Assert.True(tcs.TrySetException(new InvalidOperationException(marker)));
        typeof(SceneController).GetMethod("OnClosed", flags)!.Invoke(scene, [null, EventArgs.Empty]);
        return new WeakReference(scene.FirstComposeDisplayed);
    }
}
