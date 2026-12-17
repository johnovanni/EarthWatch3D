using System.Diagnostics;
using System.IO;
using EarthWatch3D.App.Layers;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Gfs;
using GlobeCore.Imaging;
using Xunit.Abstractions;

namespace EarthWatch3D.Tests;

[Collection("Perf")]
public class TemperatureLayerPerfTests(ITestOutputHelper output)
{
    private const int W = 4096, H = 2048;

    /// <summary>The whole compose with a temperature grid, and the same compose without it (the output gives both).</summary>
    [Theory, Trait("Category", "Perf")]
    [InlineData(true)]    // Now: a real 1440 x 721 map, smooth
    [InlineData(false)]   // Climate: 180 x 90 squares, some with no data
    public void Composes4096WithAGridUnderBudget(bool now)
    {
        var layer = now
            ? new ScalarGridImageLayer(
                Grib2Temperature.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Samples", "gfs_t2m.grib2"))).Grid,
                ColorScale.Now, true, W, H, 15)
            : new ScalarGridImageLayer(ClimateGrid(), ColorScale.Climate, false, W, H, 15);
        var baseImage = Bgra32Image.Create(W, H);
        Array.Fill(baseImage.Pixels, (byte)128);
        var composer = new GlobeImageComposer(baseImage);
        var target = Bgra32Image.Create(W, H);
        var light = new IlluminationState(new(-23, 20), 0, false);   // as the app composes while Temperature is on

        double without = Median([], "without"), with = Median([layer], "with");
        Assert.True(with < 150, $"{with:0} ms with the layer, {without:0} ms without");

        double Median(IImageLayer[] layers, string name)
        {
            composer.ComposeInto(layers, light, target);   // warm-up
            var ms = new double[9];
            for (int i = 0; i < ms.Length; i++)
            {
                long t = Stopwatch.GetTimestamp();
                composer.ComposeInto(layers, light, target);
                ms[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            }
            output.WriteLine($"{name}: {string.Join(", ", ms.Select(m => m.ToString("0")))} ms");
            Array.Sort(ms);
            output.WriteLine($"{name}: median {ms[ms.Length / 2]:0} ms");
            return ms[ms.Length / 2];
        }
    }

    private static ScalarGrid ClimateGrid()
    {
        var random = new Random(5);
        var values = new float[180 * 90];
        for (int i = 0; i < values.Length; i++) values[i] = random.Next(20) == 0 ? float.NaN : (float)(random.NextDouble() * 10 - 5);
        return new ScalarGrid(180, 90, -89, 2, -179, 2, values);
    }
}
