using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using EarthWatch3D.App.Layers;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.Core.Temperature;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.Tests;

/// <summary>Event labels over the bright temperature map: readable on every color, and unchanged without it.</summary>
public class EventLabelReadabilityTests
{
    // Every color a label can have: the storm categories (unknown, depression, storm, 1 to 5) and the quakes'.
    private static readonly Color[] LabelColors =
        [.. new[] { StormStyle.UnknownCategory, -1, 0, 1, 2, 3, 4, 5 }.Select(StormStyle.CategoryColor), EventScene.QuakeLabelColor];

    private static IEnumerable<Color> MapColors =>
        new[] { ColorScale.Now, ColorScale.Climate }.SelectMany(s => s.Stops.Select(s.Argb)).Append(ColorScale.Now.Argb(double.NaN))
            .Select(c => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c));

    // WCAG 2 contrast ratio.
    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static TextBlock AddLabel(Canvas canvas, string text, Point at, Color color, bool overTemperature)
    {
        int before = canvas.Children.Count;
        Assert.True(new LabelOverlay(canvas).TryAdd(text, at, color));
        var label = (TextBlock)canvas.Children[before];
        EventLabelsOverlayLayer.SetPlate(label, overTemperature);
        return label;
    }

    private static RenderTargetBitmap Render(Canvas canvas, int width, int height, double scale = 1)
    {
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        canvas.UpdateLayout();
        var image = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(canvas);
        return image;
    }

    private static Canvas NewCanvas(int width, int height, Color background)
    {
        var canvas = new Canvas { Width = width, Height = height, Background = new SolidColorBrush(background) };
        Render(canvas, width, height);   // LabelOverlay skips labels outside the laid-out canvas
        return canvas;
    }

    private static Color PixelAt(BitmapSource image, int x, int y)
    {
        var p = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return Color.FromRgb(p[2], p[1], p[0]);
    }

    [Fact]
    public void EveryLabelColorStandsOutFromWhatIsBehindItOnEveryMapColor() => Sta.Run(() =>
    {
        foreach (var map in MapColors)
        {
            var canvas = NewCanvas(200, 40, map);
            var label = AddLabel(canvas, "PENA C4", new Point(40, 20), Colors.White, overTemperature: true);
            var image = Render(canvas, 200, 40);
            // Just inside the plate's left edge, beside the first letter: what is drawn directly behind the text.
            var behind = PixelAt(image, (int)label.TranslatePoint(new Point(0, 0), canvas).X + 1, 20);
            foreach (var color in LabelColors)
                Assert.True(Contrast(color, behind) >= 4.5, $"{color} on {behind} over {map}: {Contrast(color, behind):F2}");
        }
    });

    [Fact]
    public void ThePlateReachesBeyondTheTextWithoutMovingItAndGoesAway() => Sta.Run(() =>
    {
        // Without Temperature: pixel for pixel the label that LabelOverlay makes, also after the plate has been there.
        var plain = NewCanvas(200, 40, Colors.Navy);
        new LabelOverlay(plain).TryAdd("PENA TS", new Point(40, 20), Colors.White);
        var canvas = NewCanvas(200, 40, Colors.Navy);
        var label = AddLabel(canvas, "PENA TS", new Point(40, 20), Colors.White, overTemperature: false);
        Assert.Equal(Pixels(Render(plain, 200, 40)), Pixels(Render(canvas, 200, 40)));
        double textLeft = TextLeft(label);

        EventLabelsOverlayLayer.SetPlate(label, true);
        Render(canvas, 200, 40);
        Assert.Equal(textLeft, TextLeft(label), 6);
        Assert.True(label.TranslatePoint(new Point(0, 0), canvas).X <= textLeft - 2);

        EventLabelsOverlayLayer.SetPlate(label, false);
        Assert.Equal(Pixels(Render(plain, 200, 40)), Pixels(Render(canvas, 200, 40)));

        double TextLeft(TextBlock t) => t.TranslatePoint(new Point(t.Padding.Left, 0), canvas).X;
        static byte[] Pixels(BitmapSource b)
        {
            var p = new byte[b.PixelWidth * b.PixelHeight * 4];
            b.CopyPixels(p, b.PixelWidth * 4, 0);
            return p;
        }
    });

    /// <summary>
    /// The picture for looking at: every label color on orange, white and dark red, as before (left) and over Temperature
    /// (right). Saved in the test output folder, or where LABEL_CHECK_PNG says.
    /// </summary>
    [Fact]
    public void SavesAPictureOfTheLabels() => Sta.Run(() =>
    {
        Color[] maps = [Color.FromRgb(245, 160, 60), Colors.White, Color.FromRgb(90, 0, 40)];
        string[] texts = ["03S", "03S TD", "PENA TS", "PENA C1", "PENA C2", "PENA C3", "PENA C4", "PENA C5", "M6.1"];
        const int w = 240, h = 250;
        var canvas = NewCanvas(w * 3, h, Colors.Black);
        for (int m = 0; m < 3; m++)
        {
            var back = new Rectangle { Width = w, Height = h, Fill = new SolidColorBrush(maps[m]) };
            Canvas.SetLeft(back, m * w);
            canvas.Children.Add(back);
            for (int i = 0; i < texts.Length; i++)
                foreach (bool over in new[] { false, true })
                    AddLabel(canvas, texts[i], new Point(m * w + (over ? 130 : 15), 20 + i * 26), LabelColors[i], over);
        }
        var file = Environment.GetEnvironmentVariable("LABEL_CHECK_PNG") ?? System.IO.Path.Combine(AppContext.BaseDirectory, "label-check.png");
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(Render(canvas, w * 3, h, scale: 2)));
        using (var f = File.Create(file)) png.Save(f);
        Assert.True(new FileInfo(file).Length > 1000);
    });
}
