using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using AstroCore.Earth;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.Core.Events;
using EarthWatch3D.Core.Geo;
using EarthWatch3D.Core.Lightning;
using EarthWatch3D.Core.Temperature;
using GlobeCore.Geo;
using GlobeCore.Wpf.Rendering;
using GlobeCore.Wpf.Viewport;
using HelixToolkit.Wpf;

namespace EarthWatch3D.Tests;

/// <summary>Flashes, quakes and storms over the bright temperature map: they show on every color, and are unchanged without it.</summary>
[Collection(ViewTests.Name)]
public class MarkReadabilityTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly DateTime T = new(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
    private const int W = 600, H = 400;

    /// <summary>The color of every stop of both scales, of two places between each two stops, and of no data.</summary>
    internal static IEnumerable<Color> MapColors()
    {
        foreach (var scale in new[] { ColorScale.Now, ColorScale.Climate })
            for (int i = 0; i < scale.Stops.Count - 1; i++)
                for (int k = i == 0 ? 0 : 1; k <= 3; k++)
                    yield return ToColor(scale.Argb(scale.Stops[i] + (scale.Stops[i + 1] - scale.Stops[i]) * k / 3));
        yield return ToColor(ColorScale.Now.Argb(double.NaN));
        static Color ToColor(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    }

    // WCAG 2 contrast ratio.
    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    // ---------------------------------------------------------------- a small globe with one of every mark

    /// <summary>A globe of one color seen from above 0°N 0°E, with lightning and events, drawn without a window.</summary>
    internal sealed class Globe
    {
        // Coarser than the app's, which is many times slower to draw; its flat faces lie at most 0.002 inside the app's, below every mark.
        private static readonly MeshGeometry3D Sphere = FrozenSphere();
        private readonly SolidColorBrush _map = new(Colors.White);
        private readonly PerspectiveCamera _camera;
        private readonly Grid _root;
        private readonly Viewport3D _viewport;
        private readonly EventScene _events;

        public Globe(int width, int height, double distance = 1.3)
        {
            _camera = new PerspectiveCamera(new Point3D(distance, 0, 0), new Vector3D(-distance, 0, 0), new Vector3D(0, 0, 1), 45) { NearPlaneDistance = 0.01, FarPlaneDistance = 100 };
            _viewport = new Viewport3D { Camera = _camera };
            _viewport.Children.Add(new ModelVisual3D { Content = new AmbientLight(Colors.White) });
            _viewport.Children.Add(new ModelVisual3D { Content = new GeometryModel3D(Sphere, new DiffuseMaterial(_map)) });
            _events = new EventScene(new HelixViewport3D { Camera = _camera }, attachToViewport: false);
            _viewport.Children.Add(_events.Root);
            var flashes = new ModelVisual3D();
            Lightning = new LightningLayer(flashes);
            _viewport.Children.Add(flashes);
            _root = new Grid { Width = width, Height = height, Children = { _viewport, Overlay } };
            Projector = new Projector(_camera, width, height);
            Distance = distance;
        }

        private double Distance { get; }
        public LightningLayer Lightning { get; }
        public Canvas Overlay { get; } = new();
        public Projector Projector { get; }
        public FrameworkElement Root => _root;
        public Color Map { set => _map.Color = value; }
        public bool OverTemperature { set => Lightning.OverTemperature = _events.OverTemperature = value; }

        public void Show(IEnumerable<LightningFlash> flashes, VisibleEvents events, bool live = false)
        {
            var buffer = new LightningBuffer(1000);
            buffer.Add(flashes.OrderBy(f => f.TimeUtc).ToList());
            Lightning.Update(new LiveLightningSource(buffer, () => false), T, TimeSpan.FromMinutes(100), show: true);
            _visible = events;
            _live = live;
        }

        private VisibleEvents _visible = VisibleEvents.None;
        private bool _live;

        public void Update()
        {
            _events.Update(_visible, T, _live, Projector, Distance);
            _events.AnimateRings(TimeSpan.FromSeconds(_ringTime += 1.5));
            _root.Measure(new Size(_root.Width, _root.Height));
            _root.Arrange(new Rect(0, 0, _root.Width, _root.Height));
            _root.UpdateLayout();
            PlaceScreenSizedVisuals(_viewport.Children);
        }

        private double _ringTime = 0.3;

        private static MeshGeometry3D FrozenSphere()
        {
            var mesh = BodyMesh.Create(1, 72, 36);
            mesh.Freeze();
            return mesh;
        }

        public BitmapSource Render(double scale = 1)
        {
            Update();
            var image = new RenderTargetBitmap((int)(_root.Width * scale), (int)(_root.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            image.Render(_root);
            return image;
        }

        // Helix sizes points, lines and billboards on each frame of a running app; there are no frames here.
        internal static void PlaceScreenSizedVisuals(Visual3DCollection visuals)
        {
            foreach (var v in visuals)
            {
                if (v is RenderingModelVisual3D)
                    v.GetType().GetMethod("OnCompositionTargetRendering", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(v, [null, null]);
                if (v is ModelVisual3D m) PlaceScreenSizedVisuals(m.Children);
            }
        }

        public Point At(double lat, double lon, double radius)
        {
            var u = new GeoPosition(lat, lon).ToUnitVector();
            Assert.True(Projector.TryProject(new Point3D(u.X * radius, u.Y * radius, u.Z * radius), out var s));
            return s;
        }
    }

    internal static LightningFlash Flash(int bucket, double lat, double lon) =>
        new(T.AddMinutes(-new[] { 5, 20, 50, 90 }[bucket]), lat, lon, 0, LightningSensor.GoesEast);

    internal static VisibleQuake Quake(int bucket, double lat, double lon, double magnitude, double ageHours = 2) =>
        new(new Earthquake($"q{bucket} {lat} {lon}", T.AddHours(-ageHours), new GeoPosition(lat, lon), "", null, magnitude, 10, "", T), new[] { 0.05, 0.2, 0.5, 0.9 }[bucket]);

    private static CycloneAdvisory Storm(double lat, double lon, double windKt) =>
        new(EventSource.Nhc, $"nhc:{lat} {lon}", T, new GeoPosition(lat, lon), "", null, "", windKt, null,
            [new GeoLine([new GeoPosition(lat, lon - 3), new GeoPosition(lat, lon)])],
            [new GeoLine([new GeoPosition(lat, lon), new GeoPosition(lat, lon + 3)])], [], []);

    private static VisibleEonet Eonet(double lat, double lon, double windKt)
    {
        var fix = new StormFix(T, new GeoPosition(lat, lon), windKt);
        return new VisibleEonet(new EonetStorm($"e{lat} {lon}", T, fix.Position, "", null, [new StormFix(T.AddHours(-6), new GeoPosition(lat, lon - 3), windKt), fix], null), fix);
    }

    private sealed class Pixels
    {
        private readonly byte[] _p;
        private readonly int _w;
        public Pixels(BitmapSource b) { _w = b.PixelWidth; _p = new byte[_w * b.PixelHeight * 4]; b.CopyPixels(_p, _w * 4, 0); }
        public byte[] Bytes => _p;
        public Color At(double x, double y) { int i = ((int)y * _w + (int)x) * 4; return Color.FromRgb(_p[i + 2], _p[i + 1], _p[i]); }

        /// <summary>
        /// Going from the middle of a mark outward in 8 directions: the best contrast with the map met on the way, in the second
        /// worst direction. (In one, a line of 1 or 2 pixels may fall between the pixels looked at.)
        /// </summary>
        public double WorstContrast(Point middle, double reach, Color map) => Enumerable.Range(0, 8).Select(d =>
        {
            var along = new Vector(Math.Cos(d * Math.PI / 4), Math.Sin(d * Math.PI / 4));
            return Enumerable.Range(0, (int)(reach * 2) + 1).Max(i => Contrast(At(middle.X + along.X * i / 2, middle.Y + along.Y * i / 2), map));
        }).Order().ElementAt(1);
    }

    private static readonly double[] Winds = [25, 45, 70, 90, 105, 120, 150];   // depression, storm, categories 1 to 5

    /// <summary>One of every mark, far apart; the second value names it and gives its place and how far it reaches.</summary>
    private static (Globe Globe, List<(string Name, Point At, double Reach)> Marks) OneOfEach()
    {
        var g = new Globe(W, H);
        var marks = new List<(string, Point, double)>();
        var flashes = new List<LightningFlash>();
        var quakes = new List<VisibleQuake>();
        for (int b = 0; b < 4; b++)
        {
            double lon = -4.5 + b * 3;
            flashes.Add(Flash(b, 3, lon));
            marks.Add(($"flash {b}", g.At(3, lon, LightningLayer.PointRadius), 4.5));
            quakes.Add(Quake(b, 1.5, lon, 2.5));   // the smallest
            quakes.Add(Quake(b, 0, lon, 5.0));
            marks.Add(($"small quake {b}", g.At(1.5, lon, EventScene.DiscRadius), 14));
            marks.Add(($"quake {b}", g.At(0, lon, EventScene.DiscRadius), 34));
        }
        var storms = new List<CycloneAdvisory>();
        var dots = new List<VisibleEonet>();
        for (int i = 0; i < Winds.Length; i++)
        {
            double lon = -6 + i * 2;
            storms.Add(Storm(-2, lon, Winds[i]) with { PastTrack = [], ForecastTrack = [] });
            marks.Add(($"storm {Winds[i]} kt", g.At(-2, lon, EventScene.GlyphRadius), 12));
            dots.Add(Eonet(-3.5, lon, Winds[i]) is var e ? e with { Storm = e.Storm with { Fixes = [e.Fix] } } : throw new InvalidOperationException());
            marks.Add(($"storm dot {Winds[i]} kt", g.At(-3.5, lon, EventScene.GlyphRadius), 9));
        }
        g.Show(flashes, new VisibleEvents(quakes, storms, [], dots));
        return (g, marks);
    }

    [Fact]
    public void EveryMarkOrItsEdgeStandsOutOnEveryMapColor() => Sta.Run(() =>
    {
        var (globe, marks) = OneOfEach();
        globe.OverTemperature = true;
        var worst = marks.ToDictionary(m => m.Name, _ => (Contrast: double.PositiveInfinity, Map: Colors.Black));
        foreach (var map in MapColors())
        {
            globe.Map = map;
            var pixels = new Pixels(globe.Render());
            foreach (var m in marks)
                if (pixels.WorstContrast(m.At, m.Reach, map) is var c && c < worst[m.Name].Contrast) worst[m.Name] = (c, map);
        }
        output.WriteLine(string.Join("\n", worst.Select(v => $"{v.Key}: {v.Value.Contrast:F2} on {v.Value.Map}")));
        Assert.True(worst.Values.All(v => v.Contrast >= 3), string.Join("\n", worst.Select(v => $"{v.Key}: {v.Value.Contrast:F2} on {v.Value.Map}")));
    });

    [Fact]
    public void TheMiddleOfEachMarkKeepsItsLegendColor() => Sta.Run(() =>
    {
        var (globe, marks) = OneOfEach();
        globe.OverTemperature = true;
        globe.Map = Color.FromRgb(245, 160, 60);
        var pixels = new Pixels(globe.Render());
        for (int b = 0; b < 4; b++)
        {
            AssertNear(LightningLayer.BucketColors[b], $"flash {b}");
            AssertNear(QuakeStyle.BucketColor(b), $"quake {b}");
            AssertNear(QuakeStyle.BucketColor(b), $"small quake {b}");
        }
        for (int i = 0; i < Winds.Length; i++)
        {
            AssertNear(StormStyle.CategoryColor(i - 1), $"storm {Winds[i]} kt");
            AssertNear(StormStyle.CategoryColor(i - 1), $"storm dot {Winds[i]} kt");
        }

        void AssertNear(Color expected, string name)
        {
            var at = marks.Single(m => m.Name == name).At;
            var c = pixels.At(at.X, at.Y);
            Assert.True(Math.Abs(c.R - expected.R) <= 3 && Math.Abs(c.G - expected.G) <= 3 && Math.Abs(c.B - expected.B) <= 3, $"{name}: {c}, not {expected}");
        }
    });

    [Fact]
    public void TracksAndTheRingOfANewQuakeHaveADarkEdgeInFrontOfTheMap() => Sta.Run(() =>
    {
        var globe = new Globe(W, H);
        globe.Show([], new VisibleEvents([Quake(0, 2, 0, 5.0, ageHours: 0.5)], [Storm(0, 0, 70)], [], [Eonet(-2, 0, 45)]), live: true);
        globe.OverTemperature = true;
        foreach (var map in MapColors())
        {
            globe.Map = map;
            var p = new Pixels(globe.Render());
            // Across each line, away from its storm: the best contrast within 4 px above and below it.
            foreach (var (name, lat, lon) in new[] { ("past track", 0.0, -2.0), ("EONET track", -2.0, -2.0) })
            {
                var at = globe.At(lat, lon, EventScene.TrackRadius);
                double best = Enumerable.Range(-8, 17).Max(i => Contrast(p.At(at.X, at.Y + i / 2.0), map));
                Assert.True(best >= 3, $"{name} on {map}: {best:F2}");
            }
        }
        // The line itself is in front of its edge all the way, and the edge shows on both sides.
        globe.Map = Colors.White;
        var white = new Pixels(globe.Render());
        for (double lon = -2.5; lon <= -1; lon += 0.1)
        {
            var at = globe.At(0, lon, EventScene.TrackRadius);
            Assert.True(white.At(at.X, at.Y) is { R: > 150 }, $"the track at {lon}: {white.At(at.X, at.Y)}");
            foreach (int side in new[] { -1, 1 })
                Assert.True(Enumerable.Range(1, 3).Min(i => white.At(at.X, at.Y + side * i).R) < 100, $"the edge at {lon}");
        }
        // The ring (0.2 of the way through its pulse) is red on red without its edge.
        globe.Map = QuakeStyle.BucketColor(0);
        var red = new Pixels(globe.Render());
        var middle = globe.At(2, 0, EventScene.DiscRadius);
        Assert.Contains(Enumerable.Range(25, 20), r => Contrast(red.At(middle.X + r, middle.Y), QuakeStyle.BucketColor(0)) >= 2);
    });

    [Fact]
    public void WithoutTemperatureTheyAreExactlyAsBefore() => Sta.Run(() =>
    {
        var (globe, marks) = OneOfEach();
        globe.Map = Color.FromRgb(245, 160, 60);
        var plain = new Pixels(globe.Render());
        var before = plain.Bytes;
        Assert.True(marks.Min(m => plain.WorstContrast(m.At, m.Reach, Color.FromRgb(245, 160, 60))) < 1.5, "or the edges are not needed");
        globe.OverTemperature = true;
        Assert.NotEqual(before, new Pixels(globe.Render()).Bytes);
        globe.OverTemperature = false;
        Assert.Equal(before, new Pixels(globe.Render()).Bytes);

        // The flashes are the points that Helix draws by itself, in the legend's colors and sizes.
        var parent = new ModelVisual3D();
        var layer = new LightningLayer(parent);
        foreach (bool on in new[] { true, false }) layer.OverTemperature = on;
        var points = parent.Children.OfType<PointsVisual3D>().ToList();
        Assert.Equal(LightningLayer.BucketSizes, points.Select(p => p.Size));
        foreach (var (p, color) in points.Zip(LightningLayer.BucketColors))
        {
            var group = Assert.IsType<MaterialGroup>(((GeometryModel3D)p.Content).Material);
            Assert.Equal(color, ((SolidColorBrush)group.Children.OfType<EmissiveMaterial>().Single().Brush).Color);
        }
    });

    [Fact]
    public void FlashesThatArriveLaterHaveTheirEdgeToo() => Sta.Run(() =>
    {
        var globe = new Globe(W, H) { OverTemperature = true };
        globe.Map = LightningLayer.BucketColors[0];
        foreach (int count in new[] { 1, 3, 2 })
        {
            globe.Lightning.Update(new LiveLightningSource(new LightningBuffer(10), () => false), T, TimeSpan.FromMinutes(1), show: false);
            globe.Show(Enumerable.Range(0, count).Select(i => Flash(0, 0, i * 2)), VisibleEvents.None);
            var pixels = new Pixels(globe.Render());
            for (int i = 0; i < count; i++)
                Assert.True(pixels.WorstContrast(globe.At(0, i * 2, LightningLayer.PointRadius), 4.5, LightningLayer.BucketColors[0]) >= 3, $"flash {i} of {count}");
        }
    });

    /// <summary>
    /// The picture for looking at: flashes, quakes, storms and the Moon's label on orange, pale blue and white, without
    /// Temperature (above) and with it (below). Saved in the test output folder, or where MARKS_CHECK_PNG says.
    /// </summary>
    [Fact]
    public void SavesAPictureOfTheMarks() => Sta.Run(() =>
    {
        const int w = 330, h = 270;
        Color[] maps = [Color.FromRgb(245, 160, 60), Color.FromRgb(170, 220, 240), Colors.White];
        var picture = new DrawingVisual();
        using (var dc = picture.RenderOpen())
            for (int row = 0; row < 2; row++)
                for (int m = 0; m < 3; m++)
                    dc.DrawImage(Panel(maps[m], row == 1), new Rect(m * w, row * h, w, h));
        var image = new RenderTargetBitmap(w * 3 * 2, h * 2 * 2, 192, 192, PixelFormats.Pbgra32);
        image.Render(picture);
        var file = Environment.GetEnvironmentVariable("MARKS_CHECK_PNG") ?? Path.Combine(AppContext.BaseDirectory, "marks-check.png");
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var f = File.Create(file)) png.Save(f);
        Assert.True(new FileInfo(file).Length > 1000);

        static BitmapSource Panel(Color map, bool overTemperature)
        {
            var g = new Globe(w, h, 1.25) { Map = map, OverTemperature = overTemperature };
            var flashes = new List<LightningFlash>();
            var quakes = new List<VisibleQuake>();
            var random = new Random(3);
            for (int b = 0; b < 4; b++)
            {
                double lon = -4.2 + b * 2.4;
                flashes.Add(Flash(b, 4.6, lon));
                for (int n = 0; n < 12; n++) flashes.Add(Flash(b, 3.5 + random.NextDouble() * 0.6, lon - 0.4 + random.NextDouble() * 0.8));   // a storm
                quakes.Add(Quake(b, 2.6, lon, 2.5));
                quakes.Add(Quake(b, 1.2, lon, 5.0));
                quakes.Add(Quake(b, 1.0, lon + 0.6, 4.0));   // overlapping
            }
            g.Show(flashes, new VisibleEvents(quakes, [Storm(-1.2, -2.5, 70), Storm(-1.2, 2.5, 45)], [], [Eonet(-2.6, 2.5, 105)]));
            // The Sun beyond the lower left corner and the Moon behind the Earth, beyond the lower edge: an arrow and a label each.
            new SunMoonOverlay(g.Overlay) { OverTemperature = overTemperature }
                .Update(g.Projector, new Vector3D(-0.2, -1, -0.8), new Point3D(-30, 5, -60), 0.5, true, Rect.Empty, Rect.Empty);
            return g.Render(2);
        }
    });
}
