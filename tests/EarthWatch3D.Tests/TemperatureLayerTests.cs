using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using AstroCore.Earth;
using EarthWatch3D.App.Layers;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Imaging;
using GlobeCore.Wpf.Layers;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.Tests;

/// <summary>A grid drawn into the globe image (ScalarGridImageLayer) and read under the mouse (TemperatureLayer).</summary>
public class TemperatureLayerTests
{
    private static readonly Lazy<ScalarGrid> Gfs = new(() =>
        Grib2Temperature.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Samples", "gfs_t2m.grib2"))).Grid);

    /// <summary>180 x 90 squares of 2°, laid out as NASA's climate file, with some squares without data.</summary>
    private static ScalarGrid Squares()
    {
        var random = new Random(7);
        var values = new float[180 * 90];
        for (int i = 0; i < values.Length; i++) values[i] = i % 11 == 0 ? float.NaN : (float)(random.NextDouble() * 10 - 5);
        return new ScalarGrid(180, 90, -89, 2, -179, 2, values);
    }

    private static uint Argb(ReadOnlySpan<byte> row, int x) =>
        (uint)(row[x * 4 + 3] << 24 | row[x * 4 + 2] << 16 | row[x * 4 + 1] << 8 | row[x * 4]);

    // ---------------------------------------------------------------- pixels

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryPixelIsTheScaleColorOfTheGridValueAtItsCenter(bool now)
    {
        var (grid, scale) = now ? (Gfs.Value, ColorScale.Now) : (Squares(), ColorScale.Climate);
        // The app's size at both poles, next to them, and both sides of the equator (each row whole, so both edges too);
        // and every row of a small image.
        Check(4096, 2048, [0, 1, 1023, 1024, 2046, 2047]);
        Check(358, 179, Enumerable.Range(0, 179));

        void Check(int w, int h, IEnumerable<int> rows)
        {
            var layer = new ScalarGridImageLayer(grid, scale, now, w, h, 15);
            Assert.Equal((ImagePass.Surface, 15), (layer.Pass, layer.Order));
            var row = new byte[w * 4];
            foreach (int y in rows)
            {
                Array.Clear(row);
                layer.BlendRow(y, row);
                double lat = 90.0 - (y + 0.5) * 180.0 / h;
                for (int x = 0; x < w; x++)
                {
                    double lon = -180.0 + (x + 0.5) * 360.0 / w;
                    uint expected = scale.Argb(now ? grid.Smooth(lat, lon) : grid.Nearest(lat, lon));
                    if (expected != Argb(row, x)) Assert.Fail($"{w}x{h} pixel ({x}, {y}): {Argb(row, x):X8}, not {expected:X8}");
                }
            }
        }
    }

    [Fact]
    public void ValuesLandOnTheRightPlacesAcrossBothSeams()
    {
        // Columns at 0°, 90°E, 180° and 90°W, rows at 90°N, 0° and 90°S, as in the GFS grid: pixels are centered every
        // 45° from 157.5°W, so which square each falls in is worked out by hand here.
        float[] v = [0, 1, 2, 3, 10, 11, 12, 13, 20, 21, 22, 23];
        var grid = new ScalarGrid(4, 3, 90, -90, 0, 90, v);
        var layer = new ScalarGridImageLayer(grid, ColorScale.Now, false, 8, 4, 15);
        int[] columns = [2, 3, 3, 0, 0, 1, 1, 2];
        int[] rows = [0, 1, 1, 2];   // 67.5°N, 22.5°N, 22.5°S, 67.5°S
        for (int y = 0; y < 4; y++)
        {
            var row = new byte[8 * 4];
            layer.BlendRow(y, row);
            Assert.Equal(columns.Select(c => ColorScale.Now.Argb(v[rows[y] * 4 + c])), Enumerable.Range(0, 8).Select(x => Argb(row, x)));
        }
    }

    [Fact]
    public void EveryPixelIsOpaqueAlsoWhereThereIsNoData()
    {
        var empty = new float[180 * 90];
        Array.Fill(empty, float.NaN);
        var layer = new ScalarGridImageLayer(new ScalarGrid(180, 90, -89, 2, -179, 2, empty), ColorScale.Climate, false, 64, 32, 15);
        var mixed = new ScalarGridImageLayer(Squares(), ColorScale.Climate, false, 64, 32, 15);
        for (int y = 0; y < 32; y++)
        {
            var row = new byte[64 * 4];   // what was there before is transparent black
            layer.BlendRow(y, row);
            Assert.All(Enumerable.Range(0, 64), x => Assert.Equal(0xFF787878u, Argb(row, x)));
            Array.Clear(row);
            mixed.BlendRow(y, row);
            Assert.All(Enumerable.Range(0, 64), x => Assert.Equal(255, row[x * 4 + 3]));
        }
    }

    [Fact]
    public void AnImageOfAnotherSizeIsRefused()
    {
        var layer = new ScalarGridImageLayer(Squares(), ColorScale.Climate, false, 64, 32, 15);
        Assert.Throws<ArgumentException>(() => layer.BlendRow(0, new byte[128 * 4]));
        Assert.Throws<ArgumentException>(() => layer.BlendRow(32, new byte[64 * 4]));
    }

    // ---------------------------------------------------------------- the reading under the mouse

    private static readonly Point Middle = new(400, 300);

    /// <summary>A camera 3 radii out, looking straight down on the place (800x600).</summary>
    private static Projector LookingAt(double lat, double lon)
    {
        var (position, look, up) = GlobeCore.Wpf.Camera.CameraRules.LookDownOn(new GeoPosition(lat, lon), 3);
        return new Projector(new PerspectiveCamera(position, look, up, 45), 800, 600);
    }

    private static TemperatureLayer Showing(ScalarGrid grid, bool smooth, List<(double Value, GeoPosition Place)>? asked = null)
    {
        var layer = new TemperatureLayer(64, 32);
        layer.Show(grid, ColorScale.Now, smooth, (v, p) => { asked?.Add((v, p)); return $"reading {asked?.Count}"; });
        layer.OnComposeDisplayed(layer.Current, composed: true);   // as the host does once it is on the globe
        return layer;
    }

    [Theory]
    [InlineData(45, -93.3)]
    [InlineData(0, 0)]
    [InlineData(10, 180)]
    [InlineData(10, -179.99)]
    [InlineData(89.9, 20)]
    [InlineData(-89.9, 20)]
    public void HoverReadsThePlaceUnderTheMouseAsItIsDrawn(double lat, double lon)
    {
        foreach (bool smooth in new[] { true, false })
        {
            var grid = smooth ? Gfs.Value : Squares();
            var asked = new List<(double Value, GeoPosition Place)>();
            var hit = Showing(grid, smooth, asked).HitTest(Middle, LookingAt(lat, lon), hover: true);
            Assert.Equal((TemperatureLayer.LayerId, "reading 1"), (hit?.LayerId, hit?.Tooltip));
            var (value, place) = Assert.Single(asked);
            Assert.Equal(lat, place.LatitudeDeg, 6);
            Assert.Equal(0, GeoPosition.NormalizeLongitude(place.LongitudeDeg - lon), 4);
            Assert.Equal(smooth ? grid.Smooth(place.LatitudeDeg, place.LongitudeDeg) : grid.Nearest(place.LatitudeDeg, place.LongitudeDeg), value);
        }
    }

    [Fact]
    public void HoverOverBothPolesGivesAReading()
    {
        foreach (double lat in new[] { 90.0, -90.0 })
        {
            var asked = new List<(double Value, GeoPosition Place)>();
            Assert.NotNull(Showing(Gfs.Value, true, asked).HitTest(Middle, LookingAt(lat, 0), hover: true));
            Assert.Equal(Gfs.Value.Nearest(lat, 0), Assert.Single(asked).Value, 3);   // the pole row is one value all around
        }
    }

    [Fact]
    public void OffTheGlobeAClickHiddenOrEmptyGivesNothing()
    {
        var projector = LookingAt(0, 0);
        var layer = Showing(Gfs.Value, true);
        Assert.NotNull(layer.HitTest(Middle, projector, hover: true));
        Assert.Null(layer.HitTest(new Point(2, 2), projector, hover: true));   // beside the globe
        // A click must find nothing, so that clicking the empty globe still clears the selected event.
        Assert.Null(layer.HitTest(Middle, projector, hover: false));

        layer.IsVisible = false;
        Assert.Null(layer.HitTest(Middle, projector, hover: true));
        layer.IsVisible = true;
        layer.Clear();
        layer.OnComposeDisplayed(null, composed: true);
        Assert.Null(layer.HitTest(Middle, projector, hover: true));
        Assert.Null(new TemperatureLayer(64, 32).HitTest(Middle, projector, hover: true));
    }

    [Fact]
    public void TheReadingIsOfTheMapOnTheGlobeNotOfOneStillBeingComposed()
    {
        static ScalarGrid All(float celsius) => new(4, 3, 90, -90, 0, 90, [.. Enumerable.Repeat(celsius, 12)]);
        var projector = LookingAt(0, 0);
        var layer = new TemperatureLayer(64, 32);
        string? Reading() => layer.HitTest(Middle, projector, hover: true)?.Tooltip;
        layer.Show(All(10), ColorScale.Now, true, (v, _) => $"{v}");
        Assert.Null(Reading());
        var first = layer.Current;
        layer.OnComposeDisplayed(first, composed: true);
        Assert.Equal("10", Reading());

        layer.Show(All(20), ColorScale.Now, true, (v, _) => $"{v}");
        var second = layer.Current;
        Assert.Equal("10", Reading());
        layer.Show(All(30), ColorScale.Now, true, (v, _) => $"{v}");   // shown while the second is being composed
        layer.OnComposeDisplayed(second, composed: true);
        Assert.Equal("20", Reading());
        layer.OnComposeDisplayed(layer.Current, composed: false);      // the compose failed: the plain globe is shown
        Assert.Null(Reading());
        layer.OnComposeDisplayed(layer.Current, composed: true);
        Assert.Equal("30", Reading());
        layer.Clear();
        Assert.Equal("30", Reading());
        layer.OnComposeDisplayed(null, composed: true);
        Assert.Null(Reading());
    }

    [Fact]
    public void ShowAndClearChangeWhatIsDrawnAndComposeAtOnce()
    {
        var layer = new TemperatureLayer(64, 32);
        Assert.Equal((TemperatureLayer.LayerId, 15), (layer.Id, layer.ZOrder));
        Assert.Null(layer.Current);
        var invalidated = new List<bool>();
        layer.Invalidated += (_, immediate) => invalidated.Add(immediate);

        layer.Show(Squares(), ColorScale.Climate, false, (_, _) => "");
        var first = Assert.IsType<ScalarGridImageLayer>(layer.Current);
        Assert.Equal((ImagePass.Surface, 15), (first.Pass, first.Order));
        layer.Show(Gfs.Value, ColorScale.Now, true, (_, _) => "");
        Assert.NotSame(first, layer.Current);   // a compose may still be reading the first one
        layer.Clear();
        Assert.Null(layer.Current);
        Assert.Equal([true, true, true], invalidated);
    }

    // ---------------------------------------------------------------- the dark lines

    [Fact]
    public void DarkLinesAreTheSameLinesIn40GrayAtAlpha200()
    {
        // A border along 10.5°N and a coastline along 10.5°S, each through the middle of a pixel row (full coverage),
        // and a slanted one of each (edges smoothed over several pixels).
        IReadOnlyList<GeoPosition> Line(double lat0, double lon0, double lat1, double lon1) => [new(lat0, lon0), new(lat1, lon1)];
        SparseOverlay? lines = null, dark = null;
        Sta.Run(() => lines = LinesImageLayer.RasterizeCoastAndBorders([Line(-10.5, 0, -10.5, 60), Line(-30, 0, -60, 40)],
                                                                       [Line(10.5, 0, 10.5, 60), Line(30, 0, 60, 40)], 360, 180));
        dark = LinesImageLayer.Darken(lines!);

        Assert.Equal(lines!.PixelIndices, dark.PixelIndices);
        Assert.Equal(lines.RowStarts, dark.RowStarts);
        int AlphaAt(SparseOverlay o, int x, int y) => o.Bgra[Array.IndexOf(o.PixelIndices, y * 360 + x) * 4 + 3];
        Assert.Equal((102, 153), (AlphaAt(lines, 210, 79), AlphaAt(lines, 210, 100)));   // the usual pale lines
        Assert.Equal((200, 200), (AlphaAt(dark, 210, 79), AlphaAt(dark, 210, 100)));
        int partly = 0;
        for (int n = 0; n < dark.Count; n++)
        {
            Assert.Equal((40, 40, 40), (dark.Bgra[n * 4], dark.Bgra[n * 4 + 1], dark.Bgra[n * 4 + 2]));
            int full = lines.PixelIndices[n] / 360 < 90 ? 102 : 153, pale = lines.Bgra[n * 4 + 3], a = dark.Bgra[n * 4 + 3];
            if (pale < full) partly++;
            if (pale > 10) Assert.InRange(a, pale * 200.0 / full - 1, pale * 200.0 / full + 1);   // as much of the pixel covered as before
            else Assert.InRange(a, 1, 20);
        }
        Assert.True(partly > 50, $"{partly} smoothed pixels");
    }
}
