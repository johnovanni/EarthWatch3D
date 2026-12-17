using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using EarthWatch3D.App.Layers;
using EarthWatch3D.App.Rendering;
using EarthWatch3D.App.ViewModels;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.Tests;

[Collection(ViewTests.Name)]
public class SunMoonOverlayTests
{   // 1100x700 overlay; the card at the top right, as in the main window (12 px margin, 230 px wide).
    private const double W = 1100, H = 700;
    private static readonly Rect Card = new(W - 12 - 230, 12, 230, 140);

    private static Rect KeepOut()
    {
        var r = Card;
        r.Inflate(SunMoonOverlay.LabelWidth / 2 + SunMoonOverlay.ArrowSize / 2, SunMoonOverlay.LabelHeight / 2 + SunMoonOverlay.ArrowSize / 2);
        return r;
    }

    [Fact]
    public void ArrowAwayFromTheCardIsUnchanged()
    {
        var p = new Point(SunMoonOverlay.Inset, 300);
        Assert.Equal(p, SunMoonOverlay.AvoidCard(p, Card, W, H));
    }

    [Fact]
    public void ArrowBelowTheCardIsUnchanged()
    {
        var p = new Point(W - SunMoonOverlay.Inset, 400);
        Assert.Equal(p, SunMoonOverlay.AvoidCard(p, Card, W, H));
    }

    [Theory]
    [InlineData(W - SunMoonOverlay.Inset, 60)]    // right edge, beside the card
    [InlineData(W - 150, SunMoonOverlay.Inset)]   // top edge, above the card
    [InlineData(W - 290, SunMoonOverlay.Inset)]   // top edge, left of the card but close enough for the label to overlap
    public void ArrowInTheCardMovesDownTheRightEdgeToJustBelowIt(double x, double y)
    {
        var r = SunMoonOverlay.AvoidCard(new Point(x, y), Card, W, H);
        Assert.Equal(W - SunMoonOverlay.Inset, r.X, 9);
        Assert.False(KeepOut().Contains(r));
        Assert.InRange(r.Y, KeepOut().Bottom, KeepOut().Bottom + 2);
    }

    [Fact]
    public void ShortWindowClampsToTheBottomOfTheEdge()
    {
        var r = SunMoonOverlay.AvoidCard(new Point(W - SunMoonOverlay.Inset, 60), Card, W, 150);
        Assert.Equal(new Point(W - SunMoonOverlay.Inset, 150 - SunMoonOverlay.Inset), r);
    }

    // The Temperature card: at the bottom, just right of the layer strip.
    private static readonly Rect Temperature = new(70, 500, 375, 188);

    private static Rect TemperatureKeepOut()
    {
        var r = Temperature;
        r.Inflate(SunMoonOverlay.LabelWidth / 2 + SunMoonOverlay.ArrowSize / 2, SunMoonOverlay.LabelHeight / 2 + SunMoonOverlay.ArrowSize / 2);
        return r;
    }

    [Theory]
    [InlineData(200, H - SunMoonOverlay.Inset)]
    [InlineData(500, H - SunMoonOverlay.Inset)]   // right of the card, but close enough for the label to overlap
    public void AnArrowAtTheBottomMovesRightPastTheTemperatureCard(double x, double y)
    {
        var r = SunMoonOverlay.AvoidTemperatureCard(new Point(x, y), Temperature, W, H);
        Assert.Equal(H - SunMoonOverlay.Inset, r.Y, 9);
        Assert.InRange(r.X, TemperatureKeepOut().Right, TemperatureKeepOut().Right + 2);
    }

    [Theory]
    [InlineData(490)]
    [InlineData(600)]
    [InlineData(H - SunMoonOverlay.Inset)]   // the corner
    public void AnArrowAtTheLeftMovesUpPastTheTemperatureCard(double y)
    {
        var r = SunMoonOverlay.AvoidTemperatureCard(new Point(SunMoonOverlay.Inset, y), Temperature, W, H);
        Assert.Equal(SunMoonOverlay.Inset, r.X, 9);
        Assert.InRange(r.Y, TemperatureKeepOut().Top - 2, TemperatureKeepOut().Top);
    }

    [Fact]
    public void ArrowsAwayFromTheTemperatureCardOrWithoutItAreUnchanged()
    {
        foreach (var p in new[] { new Point(SunMoonOverlay.Inset, 300), new Point(800, H - SunMoonOverlay.Inset), new Point(W - SunMoonOverlay.Inset, 600) })
            Assert.Equal(p, SunMoonOverlay.AvoidTemperatureCard(p, Temperature, W, H));
        var under = new Point(200, H - SunMoonOverlay.Inset);
        Assert.Equal(under, SunMoonOverlay.AvoidTemperatureCard(under, Rect.Empty, W, H));
    }

    [Fact]
    public void InASmallWindowItStaysInside()
    {
        Assert.Equal(new Point(400 - SunMoonOverlay.Inset, 260),
            SunMoonOverlay.AvoidTemperatureCard(new Point(200, 260), new Rect(70, 100, 300, 188), 400, 300));
        Assert.Equal(new Point(SunMoonOverlay.Inset, SunMoonOverlay.Inset),
            SunMoonOverlay.AvoidTemperatureCard(new Point(SunMoonOverlay.Inset, 100), new Rect(70, 20, 300, 188), 400, 300));
    }

    [Fact]
    public void EveryArrowAndLabelOfTheRealWindowKeepsClearOfTheTemperatureCard() => Sta.Run(() =>
    {
        var canvas = new Canvas();
        var card = new Border { Width = 375, Height = 188, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(70, 12, 12, 12) };
        var sunCard = new Border { Visibility = Visibility.Collapsed };
        var root = new Grid { Children = { canvas, card, sunCard } };
        var sm = new SunMoonViewModel();
        var layer = new SunMoonOverlayLayer(canvas, sunCard, sm) { OverTemperature = true, TemperatureCard = card };
        void Layout() { root.Measure(new Size(W, H)); root.Arrange(new Rect(0, 0, W, H)); root.UpdateLayout(); }
        Layout();
        var where = Bounds(card);
        Assert.Equal(new Rect(70, H - 12 - 188, 375, 188), where);
        int near = 0;
        // Look from everywhere around a fixed Sun and Moon, so the arrows go all around the edge.
        for (int lat = -75; lat <= 75; lat += 15)
            for (int lon = 0; lon < 360; lon += 10)
            {
                double a = lat * Math.PI / 180, b = lon * Math.PI / 180;
                var eye = new Vector3D(3 * Math.Cos(a) * Math.Cos(b), 3 * Math.Cos(a) * Math.Sin(b), 3 * Math.Sin(a));
                var camera = new PerspectiveCamera((Point3D)eye, -eye, new Vector3D(0, 0, 1), 45);
                card.Visibility = Visibility.Collapsed;
                Layout();
                layer.Render(canvas, new Projector(camera, W, H));
                Layout();
                if (Shown().Any(r => r.IntersectsWith(where))) near++;
                card.Visibility = Visibility.Visible;
                Layout();
                layer.Render(canvas, new Projector(camera, W, H));
                Layout();
                foreach (var r in Shown()) Assert.False(r.IntersectsWith(where), $"{r} at {lat}, {lon}");
            }
        Assert.True(near > 20, $"only {near} views test anything");

        IEnumerable<Rect> Shown() => canvas.Children.OfType<FrameworkElement>()
            .Where(e => e.Visibility == Visibility.Visible && e is TextBlock { Text: var t } && !t.Contains("Earth") || e is System.Windows.Shapes.Path { Visibility: Visibility.Visible })
            .Select(e => Bounds(e));
        Rect Bounds(FrameworkElement e) => e.TransformToAncestor(root).TransformBounds(
            e is System.Windows.Shapes.Path ? VisualTreeHelper.GetDescendantBounds(e) : new Rect(e.RenderSize));
    });

    [Fact]
    public void APlateHugsTheLabelWhichStaysWhereItWas() => Sta.Run(() =>
    {
        var canvas = new Canvas();
        var overlay = new SunMoonOverlay(canvas);
        var camera = new PerspectiveCamera(new Point3D(3, 0, 0), new Vector3D(-3, 0, 0), new Vector3D(0, 0, 1), 45);
        double before = Middle();
        overlay.OverTemperature = true;
        Assert.Equal(before, Middle(), 0.6);
        var label = canvas.Children.OfType<TextBlock>().First();
        Assert.NotNull(label.Background);
        Assert.True(label.ActualWidth < 60, $"the plate behind \"{label.Text}\" is {label.ActualWidth} wide");
        overlay.OverTemperature = false;
        Assert.Equal(before, Middle(), 6);

        double Middle()
        {
            overlay.Update(new Projector(camera, W, H), new Vector3D(0, 1, 0), new Point3D(0, -60, 0), 0.5, true, Rect.Empty, Rect.Empty);
            canvas.Measure(new Size(W, H)); canvas.Arrange(new Rect(0, 0, W, H)); canvas.UpdateLayout();
            var sun = canvas.Children.OfType<TextBlock>().First();
            Assert.Equal(("Sun", Visibility.Visible), (sun.Text, sun.Visibility));
            return sun.TranslatePoint(new Point(sun.ActualWidth / 2, 0), canvas).X;
        }
    });

    [Fact]
    public void EmptyCardChangesNothing()
    {
        var p = new Point(W - SunMoonOverlay.Inset, 60);
        Assert.Equal(p, SunMoonOverlay.AvoidCard(p, Rect.Empty, W, H));
    }
}
