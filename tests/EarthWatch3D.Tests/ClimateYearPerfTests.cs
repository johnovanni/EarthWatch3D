using System.Diagnostics;
using EarthWatch3D.App.Layers;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;
using GlobeCore.Earth;
using GlobeCore.Imaging;
using Xunit.Abstractions;

namespace EarthWatch3D.Tests;

/// <summary>
/// The design's target for Climate: a new year (or the Climate view opened) is on the globe image within 250 ms of its map
/// being in memory. Measured from the maps (NASA's real ones, four years) to the composed 4096 x 2048 image, with the dark
/// coastlines Temperature draws; the picture reaching the screen after that is WPF's own.
/// </summary>
[Collection("Perf")]
public class ClimateYearPerfTests(ITestOutputHelper output)
{
    private const int W = 4096, H = 2048;
    private const double BudgetMs = 250;

    private static IImageLayer Coastlines()
    {
        SparseOverlay? lines = null;
        Sta.Run(() => lines = LinesImageLayer.RasterizeCoastAndBorders(NaturalEarthLines.Coastlines(), [], W, H));
        return new SparseOverlayLayer(LinesImageLayer.Darken(lines!), ImagePass.AboveNight, LinesImageLayer.Order);
    }

    private static Bgra32Image Base()
    {
        var image = Bgra32Image.Create(W, H);
        Array.Fill(image.Pixels, (byte)128);
        return image;
    }

    /// <summary>What the app does for a year: the grid colored into an image layer, and the globe composed from it.</summary>
    private static double Show(GlobeImageComposer composer, Bgra32Image target, ClimateYear year, IImageLayer coast)
    {
        var light = new IlluminationState(new(-23, 20), 0, false);   // as the app composes while Temperature is on
        long t = Stopwatch.GetTimestamp();
        var layer = new ScalarGridImageLayer(year.Map, ColorScale.Climate, false, W, H, TemperatureLayer.Order);
        composer.ComposeInto([coast, layer], light, target);
        return Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    }

    [Fact, Trait("Category", "Perf")]
    public void AYearChangeAndTheFirstOpeningOfClimateAreUnder250Ms()
    {
        var years = ClimateTestRecords.SampleYears;
        var coast = Coastlines();
        var target = Bgra32Image.Create(W, H);

        // (b) The first opening: a composer that has never composed, the first year shown, nothing warmed up in the test
        // (the first of the run in this process also pays for JIT, as the first opening in the app does).
        var opening = new List<double>();
        for (int i = 0; i < 5; i++) opening.Add(Show(new GlobeImageComposer(Base()), target, years.Single(y => y.Year == 2025), coast));
        output.WriteLine($"first opening of Climate: {string.Join(", ", opening.Select(m => m.ToString("0")))} ms (the first is the cold one)");

        // (a) A year change: the composer has composed before; the years follow one another as Play does.
        var composer = new GlobeImageComposer(Base());
        Show(composer, target, years[0], coast);
        var changes = new List<double>();
        for (int round = 0; round < 4; round++)
            foreach (var year in years.Skip(round % 2 == 0 ? 1 : 0).Concat(years.Take(1)))
                changes.Add(Show(composer, target, year, coast));
        output.WriteLine($"{changes.Count} year changes: {string.Join(", ", changes.Select(m => m.ToString("0")))} ms");
        var sorted = changes.Order().ToList();
        output.WriteLine($"year change: median {sorted[sorted.Count / 2]:0} ms, slowest {sorted[^1]:0} ms");
        output.WriteLine($"first opening: cold {opening[0]:0} ms, median of the five {opening.Order().ElementAt(2):0} ms");

        Assert.True(opening[0] < BudgetMs, $"the first opening took {opening[0]:0} ms");
        Assert.True(sorted[^1] < BudgetMs, $"a year change took {sorted[^1]:0} ms");
    }
}
