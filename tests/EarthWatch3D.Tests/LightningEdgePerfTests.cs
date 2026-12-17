using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.Core.Lightning;
using GlobeCore.Wpf.Viewport;
using HelixToolkit.Wpf;
using Xunit.Abstractions;

namespace EarthWatch3D.Tests;

[Collection("Perf")]
public class LightningEdgePerfTests(ITestOutputHelper output)
{
    private const int W = 1100, H = 680, Flashes = 25_000, Frames = 25;

    /// <summary>
    /// What the dark edge of the flashes costs while the globe turns. The same frames are drawn in turn without flashes, with
    /// plain ones, with edged ones (Temperature on) and, for comparison, with plain ones over a second set of larger dark
    /// points. WPF draws a picture like this in software, so the app's graphics card needs far less time for the same frame; what it
    /// shares with the app is the work for each flash on the UI thread, given on its own.
    /// </summary>
    [Fact, Trait("Category", "Perf")]
    public void EdgesCostLittleWith25000Flashes() => Sta.Run(() =>
    {
        var now = new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc);
        var random = new Random(1);
        var buffer = new LightningBuffer(Flashes + 10);
        buffer.Add(Enumerable.Range(0, Flashes).Select(_ => new LightningFlash(now.AddSeconds(-random.NextDouble() * 899),
            Math.Asin(random.NextDouble() * 2 - 1) * 180 / Math.PI, random.NextDouble() * 360 - 180, 0, LightningSensor.GoesEast)).OrderBy(f => f.TimeUtc).ToList());
        var source = new LiveLightningSource(buffer, () => false);
        var picture = new WriteableBitmap(4096, 2048, 96, 96, PixelFormats.Bgr32, null);
        var globe = new GeometryModel3D(BodyMesh.Create(), new DiffuseMaterial(new ImageBrush(picture)));
        var names = new[] { "no flashes", "plain", "edged", "dark set under" };
        var scenes = names.Select(Scene).ToArray();
        var target = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        var pixel = new byte[4];
        var frame = names.Select(_ => new List<double>()).ToArray();
        var place = names.Select(_ => new List<double>()).ToArray();
        for (int f = -3; f < Frames; f++)   // the first three warm up
            for (int k = 0; k < scenes.Length; k++)
            {
                int s = (k + f + 3) % scenes.Length;   // each goes first in turn
                var camera = (PerspectiveCamera)scenes[s].Camera;
                double a = f * 0.1;
                camera.Position = new(3 * Math.Cos(a), 3 * Math.Sin(a), 0);
                camera.LookDirection = new(-3 * Math.Cos(a), -3 * Math.Sin(a), 0);
                long t = Stopwatch.GetTimestamp();
                MarkReadabilityTests.Globe.PlaceScreenSizedVisuals(scenes[s].Children);
                double placed = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                target.Clear();
                target.Render(scenes[s]);
                target.CopyPixels(new Int32Rect(W / 2, H / 2, 1, 1), pixel, 4, 0);
                double all = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                if (f < 0) continue;
                place[s].Add(placed);
                frame[s].Add(all);
            }
        for (int s = 0; s < scenes.Length; s++)
            output.WriteLine($"{names[s],-15} UI thread {Median(place[s]),5:0.0} ms, whole frame {Median(frame[s]),5:0} ms (fastest {frame[s].Min():0})");
        // Frame by frame against the plain one beside it: the machine's own ups and downs then count for both.
        double Ratio(int s) => Median([.. frame[s].Zip(frame[1], (x, plain) => x / plain)]);
        output.WriteLine($"against plain: edged x{Ratio(2):0.00}, dark set under x{Ratio(3):0.00}");
        Assert.True(Ratio(2) < 1.2, $"the edges make a frame {Ratio(2):0.00} times as long");

        Viewport3D Scene(string name)
        {
            var viewport = new Viewport3D { Width = W, Height = H, Camera = new PerspectiveCamera(new(3, 0, 0), new(-3, 0, 0), new(0, 0, 1), 45) };
            viewport.Children.Add(new ModelVisual3D { Content = new AmbientLight(Colors.White) });
            viewport.Children.Add(new ModelVisual3D { Content = globe });
            if (name != "no flashes")
            {
                var root = new ModelVisual3D();
                var layer = new LightningLayer(root) { OverTemperature = name == "edged" };
                layer.Update(source, now, TimeSpan.FromMinutes(15), show: true);
                Assert.Equal(Flashes, layer.PointCount);
                if (name == "dark set under")
                    viewport.Children.Add(new PointsVisual3D { Color = Colors.Black, Size = 6, Points = [.. root.Children.OfType<PointsVisual3D>().SelectMany(p => p.Points)] });
                viewport.Children.Add(root);
            }
            viewport.Measure(new Size(W, H));
            viewport.Arrange(new Rect(0, 0, W, H));
            viewport.UpdateLayout();
            return viewport;
        }
    });

    private static double Median(IReadOnlyList<double> values) => values.Order().ElementAt(values.Count / 2);
}
