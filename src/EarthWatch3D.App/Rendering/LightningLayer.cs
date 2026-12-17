using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using AstroCore.Earth;
using EarthWatch3D.Core.Lightning;
using HelixToolkit.Wpf;

namespace EarthWatch3D.App.Rendering;

/// <summary>
/// Lightning flashes on the globe: one point per flash, coloured by age within the display window (four
/// <see cref="PointsVisual3D"/>, one per age bucket). Rebuilt at most once a second. UI thread only.
/// At most the newest <see cref="MaxDrawnFlashes"/> flashes of the window are drawn (the buffer keeps them all).
/// </summary>
public sealed class LightningLayer
{
    public const double PointRadius = 1.004;
    /// <summary>
    /// The most flashes drawn at once: the newest of the window. 100,000 points rotate at about 11 fps, 25,000 at about 39
    /// (docs/perf.md), and a 60-minute window in storm season can hold 100,000.
    /// </summary>
    public const int MaxDrawnFlashes = 30_000;
    /// <summary>
    /// True now that the MTG (EUMETSAT) lightning feed exists. When false the legend, the credit line and the Settings key
    /// section say MTG is coming rather than promise it.
    /// </summary>
    public const bool MtgAvailable = true;
    public const string LegendTitle = MtgAvailable ? "Lightning (GOES GLM, MTG LI)" : "Lightning (GOES GLM)";
    public const string Attribution = MtgAvailable ? "GOES GLM: NOAA. MTG LI: Contains EUMETSAT data." : "GOES GLM: NOAA.";
    public const string MtgComingLine = "MTG (Europe, Africa): coming in a later version";
    /// <summary>The Settings dialog's label for the EUMETSAT key.</summary>
    public const string SettingsKeyLabel = MtgAvailable
        ? "EUMETSAT consumer key (for MTG lightning over Europe and Africa)"
        : "EUMETSAT consumer key (for the coming MTG lightning over Europe and Africa)";
    /// <summary>The Settings dialog's note under the EUMETSAT key and secret.</summary>
    public const string SettingsKeyNote =
        (MtgAvailable ? "" : "The key is stored now and used when MTG lightning arrives in a later version. ")
        + "The key stays on this computer, encrypted for your Windows account. Leave the secret empty to keep the saved one; clear the key to remove it.";
    /// <summary>
    /// A newest MTG flash older than this is called delayed. A product appears about 40 s after its 10 minutes end, so the
    /// newest flash is up to about 11 minutes old before the next product arrives; past 15 minutes something is late.
    /// </summary>
    public static readonly TimeSpan MtgDelayed = TimeSpan.FromMinutes(15);
    private const string MtgRhythm = " (updates every 10 min)";
    public static readonly TimeSpan RebuildInterval = TimeSpan.FromSeconds(1);

    /// <summary>Upper age limits as percent of the window for buckets 0, 1 and 2 (bucket 3 is everything older).</summary>
    private static readonly int[] LimitPercent = [10, 35, 70];
    public static readonly Color[] BucketColors =
    [
        Color.FromRgb(0xFF, 0xF0, 0xB0), Color.FromRgb(0xFF, 0xD8, 0x4A), Color.FromRgb(0xFF, 0x9A, 0x2E), Color.FromRgb(0xB4, 0x60, 0x2A),
    ];
    public static readonly double[] BucketSizes = [4, 3.5, 3, 2.5];

    /// <summary>
    /// The width of the dark edge on each side of a flash, and of the light line around it (pixels), by bucket: the oldest
    /// flashes' brown is too dark for the dark ends of the temperature scales.
    /// </summary>
    private static readonly (double Dark, double Light)[] Edges = [(1.5, 0), (1.5, 0), (1.5, 0), (1.5, 1)];
    private static readonly Material?[] EdgedMaterials = new Material?[4];   // frozen, made when first needed

    private readonly PointsVisual3D[] _visuals = new PointsVisual3D[4];
    private readonly Material[] _plainMaterials = new Material[4];
    private bool _overTemperature;
    private bool _shown;
    private TimeSpan _builtWindow;
    private DateTime _builtAtUtc;
    private bool _built;

    public LightningLayer(HelixViewport3D viewport) : this((viewport ?? throw new ArgumentNullException(nameof(viewport))).Children) { }

    /// <summary>Puts the point visuals in <paramref name="parent"/> instead of a viewport (a layer's root).</summary>
    public LightningLayer(ModelVisual3D parent) : this((parent ?? throw new ArgumentNullException(nameof(parent))).Children) { }

    private LightningLayer(Visual3DCollection children)
    {
        for (int i = 0; i < _visuals.Length; i++)
        {
            _visuals[i] = new PointsVisual3D { Color = BucketColors[i], Size = BucketSizes[i] };
            _plainMaterials[i] = ModelOf(_visuals[i]).Material;
            children.Add(_visuals[i]);
        }
    }

    /// <summary>
    /// The flashes lie over the bright temperature colors, some of which are their own: each has a dark edge. It is part of
    /// the same square (a picture of the mark instead of one color), so there are as many triangles as without it; a second,
    /// larger set of dark points behind the flashes costs twice the work, and its squares cover their neighbors (docs/perf.md).
    /// </summary>
    public bool OverTemperature
    {
        get => _overTemperature;
        set
        {
            if (_overTemperature == value) return;
            _overTemperature = value;
            for (int i = 0; i < _visuals.Length; i++)
            {
                _visuals[i].Size = value ? EdgedSize(i) : BucketSizes[i];
                ModelOf(_visuals[i]).Material = value ? EdgedMaterials[i] ??= EdgedMaterial(i) : _plainMaterials[i];
                PlacePicture(i);
            }
        }
    }

    private static double EdgedSize(int bucket) => BucketSizes[bucket] + 2 * (Edges[bucket].Dark + Edges[bucket].Light);

    // PointsVisual3D draws all its points as one mesh, a square of 4 corners for each.
    private static GeometryModel3D ModelOf(PointsVisual3D v) => (GeometryModel3D)v.Content;

    // Each square shows the whole picture. The corners of a square come row by row; the picture is the same from all sides.
    private void PlacePicture(int bucket)
    {
        var mesh = (MeshGeometry3D)ModelOf(_visuals[bucket]).Geometry;
        if (!_overTemperature) { mesh.ClearValue(MeshGeometry3D.TextureCoordinatesProperty); return; }
        int count = _visuals[bucket].Points.Count * 4;
        if (mesh.TextureCoordinates is { } have && have.Count == count) return;
        var corners = new PointCollection(count);
        for (int n = 0; n < count; n += 4)
        {
            corners.Add(new Point(0, 0)); corners.Add(new Point(1, 0));
            corners.Add(new Point(0, 1)); corners.Add(new Point(1, 1));
        }
        corners.Freeze();
        mesh.TextureCoordinates = corners;
    }

    // Two picture elements to a pixel: the sizes are whole and half pixels.
    private static Material EdgedMaterial(int bucket)
    {
        int size = (int)Math.Round(EdgedSize(bucket) * 2), light = (int)(Edges[bucket].Light * 2), dark = light + (int)(Edges[bucket].Dark * 2);
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int fromSide = Math.Min(Math.Min(x, y), Math.Min(size - 1 - x, size - 1 - y));
                var c = fromSide < light ? MarkEdge.Light : fromSide < dark ? MarkEdge.Dark : BucketColors[bucket];
                int p = (y * size + x) * 4;
                (pixels[p], pixels[p + 1], pixels[p + 2], pixels[p + 3]) = (c.B, c.G, c.R, 255);
            }
        var picture = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        var brush = new ImageBrush(picture);
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);   // smoothed, the thin edge would be gray
        var material = new DiffuseMaterial(brush);   // the scene's light is white, so the colors are exact
        material.Freeze();
        return material;
    }

    /// <summary>Flashes currently drawn (at most <see cref="MaxDrawnFlashes"/>).</summary>
    public int PointCount { get; private set; }

    /// <summary>Flashes inside the window at the last rebuild, drawn or not (0 while hidden).</summary>
    public int FlashCountInWindow { get; private set; }

    /// <summary>Age bucket 0 (newest) to 3 for a flash of this age in a window.</summary>
    public static int Bucket(TimeSpan age, TimeSpan window)
    {
        for (int i = 0; i < LimitPercent.Length; i++)
            if (age.Ticks * 100 < window.Ticks * LimitPercent[i]) return i;
        return 3;
    }

    /// <summary>Lightning is live only: a source without history is not shown while the display is not live.</summary>
    public static bool IsShown(bool layerOn, bool live, bool supportsHistory) => layerOn && (live || supportsHistory);

    /// <summary>
    /// Draws the flashes of the last <paramref name="window"/> up to <paramref name="nowUtc"/>, or nothing if <paramref name="show"/> is false.
    /// Rebuilds at most once a second, except at once when <paramref name="show"/> or the window changed.
    /// </summary>
    public void Update(ILightningSource source, DateTime nowUtc, TimeSpan window, bool show)
    {
        ArgumentNullException.ThrowIfNull(source);
        bool force = !_built || show != _shown || window != _builtWindow;
        if (!force && (nowUtc - _builtAtUtc < RebuildInterval && nowUtc >= _builtAtUtc)) return;
        _built = true; _shown = show; _builtWindow = window; _builtAtUtc = nowUtc;

        if (!show || window <= TimeSpan.Zero)
        {
            if (PointCount > 0) for (int i = 0; i < _visuals.Length; i++) SetPoints(i, new Point3DCollection());
            PointCount = 0;
            FlashCountInWindow = 0;
            return;
        }
        var flashes = source.GetFlashes(nowUtc - window, nowUtc.AddTicks(1));   // in time order
        var buckets = new Point3DCollection[4];
        for (int i = 0; i < buckets.Length; i++) buckets[i] = new Point3DCollection();
        int count = 0;
        // Over the cap only the newest are drawn: the tail of the list. Their age buckets are still against the window.
        for (int n = Math.Max(0, flashes.Count - MaxDrawnFlashes); n < flashes.Count; n++)
        {
            var f = flashes[n];
            var age = nowUtc - f.TimeUtc;
            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
            var u = new GeoPosition(f.Lat, f.Lon).ToUnitVector();
            buckets[Bucket(age, window)].Add(new Point3D(u.X * PointRadius, u.Y * PointRadius, u.Z * PointRadius));
            count++;
        }
        for (int i = 0; i < buckets.Length; i++) SetPoints(i, buckets[i]);
        PointCount = count;
        FlashCountInWindow = flashes.Count;
    }

    private void SetPoints(int bucket, Point3DCollection points)
    {
        _visuals[bucket].Points = points;
        PlacePicture(bucket);
    }

    /// <summary>
    /// One line per sensor: how long ago its newest flash was, for the legend tooltip. While <paramref name="mtgAvailable"/>
    /// is false the MTG line says it is coming. When <paramref name="flashesInWindow"/> is over
    /// <see cref="MaxDrawnFlashes"/> a last line says only the newest are drawn.
    /// </summary>
    public static string LegendNote(LightningCoverage c, DateTime nowUtc, bool mtgAvailable = MtgAvailable, int flashesInWindow = 0)
    {
        ArgumentNullException.ThrowIfNull(c);
        var lines = new[]
        {
            Line("GOES-East", c.NewestGoesEastUtc, nowUtc),
            Line("GOES-West", c.NewestGoesWestUtc, nowUtc),
            !mtgAvailable ? MtgComingLine
                : !c.MtgSetUp ? "MTG: not set up (Settings)"
                : c.MtgState switch
                {
                    MtgFeedState.KeyRejected => "MTG: key rejected (Settings)",
                    MtgFeedState.Paused => "MTG: paused (daily limit)",
                    MtgFeedState.NotInView => "MTG: not in view",
                    _ => Line("MTG", c.NewestMtgUtc, nowUtc, delayedAfter: MtgDelayed, rhythm: MtgRhythm),
                },
        };
        var note = string.Join('\n', lines);
        return flashesInWindow > MaxDrawnFlashes
            ? note + '\n' + string.Create(CultureInfo.InvariantCulture, $"Showing the newest {MaxDrawnFlashes:N0} of {flashesInWindow:N0} flashes.")
            : note;
    }

    private static string Line(string name, DateTime? newest, DateTime nowUtc, TimeSpan? delayedAfter = null, string rhythm = "")
    {
        if (newest is not { } t) return $"{name}: no flashes yet{rhythm}";
        var age = nowUtc - t;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        string text = string.Create(CultureInfo.InvariantCulture, $"{name}: newest flash {Ago(age)} ago");
        return delayedAfter is { } limit && age > limit ? text + " (delayed)" : text + rhythm;
    }

    private static string Ago(TimeSpan age) =>
        age.TotalSeconds < 60 ? $"{(int)age.TotalSeconds} s"
        : age.TotalMinutes < 60 ? $"{(int)age.TotalMinutes} min"
        : $"{(int)age.TotalHours} h";
}
