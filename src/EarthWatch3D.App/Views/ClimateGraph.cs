using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.Core.Temperature;

namespace EarthWatch3D.App.Views;

/// <summary>
/// The small graph on the Climate card: the global average of every year as a line, in °F from the 1951–1980 average (the
/// brighter line at 0). The year shown has a white dot, with its value above; the year in progress is a
/// hollow ring, drawn over the dot where they meet, and the same ring stands by its label below. Clicking or
/// dragging chooses a year.
/// </summary>
public sealed class ClimateGraph : FrameworkElement
{
    private const double Left = 46, Right = 12, Top = 24, Bottom = 20;   // room for the °F, the half dot, the value and the years
    private const double LabelSize = 13, ValueSize = 15;
    /// <summary>The ring of the year in progress. Two neighboring years are only 2 px apart, so it and the dot are small.</summary>
    internal const double PartYearRadius = 3.25;
    private const double DotRadius = 5;

    private static readonly Typeface Face = new("Segoe UI"), Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush TextBrush = Frozen(0xFF, 0xC8, 0xCD, 0xD8), Card = Frozen(0xFF, 0x10, 0x16, 0x24);
    private static readonly Pen Line = Frozen(Frozen(0xFF, 0x8F, 0xC1, 0xEA), 2), Zero = Frozen(Frozen(0xFF, 0xA8, 0xB0, 0xC0), 1),
        Grid = Frozen(Frozen(0xFF, 0x33, 0x3B, 0x4E), 1), Guide = Frozen(Frozen(0xFF, 0x77, 0x81, 0x96), 1),
        PartYear = Frozen(Line.Brush, 1.75), Ring = Frozen(Card, 2), SelectedRing = Frozen(Brushes.White, 2.5);

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<ClimatePoint>), typeof(ClimateGraph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedYearProperty = DependencyProperty.Register(nameof(SelectedYear), typeof(int), typeof(ClimateGraph),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>One point a year, in order.</summary>
    public IReadOnlyList<ClimatePoint>? Points { get => (IReadOnlyList<ClimatePoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }

    public int SelectedYear { get => (int)GetValue(SelectedYearProperty); set => SetValue(SelectedYearProperty, value); }

    // ---------------------------------------------------------------- where things are

    /// <summary>The lowest and highest °F shown: a whole degree below the coolest year, and a little above the warmest.</summary>
    private (double Low, double High) Range()
    {
        double low = 0, high = 0;
        foreach (var p in Points!) (low, high) = (Math.Min(low, Fahrenheit(p)), Math.Max(high, Fahrenheit(p)));
        return (Math.Floor(low), high + 0.1);
    }

    // A difference: ×1.8 only.
    private static double Fahrenheit(ClimatePoint p) => p.Celsius * 1.8;

    private double X(int year)
    {
        int first = Points![0].Year, last = Points[^1].Year;
        double width = Math.Max(0, ActualWidth - Left - Right);
        return last == first ? Left + width : Left + (year - first) * width / (last - first);
    }

    private double Y(double fahrenheit, (double Low, double High) range) =>
        Top + (range.High - fahrenheit) / (range.High - range.Low) * Math.Max(0, ActualHeight - Top - Bottom);

    /// <summary>Where a year's point is drawn.</summary>
    internal Point Place(ClimatePoint p) => new(X(p.Year), Y(Fahrenheit(p), Range()));

    /// <summary>The year at a place across the graph; beside it the first or the last (0 with no points).</summary>
    internal int YearAt(double x)
    {
        if (Points is not { Count: > 0 } points) return 0;
        int first = points[0].Year, last = points[^1].Year;
        double width = ActualWidth - Left - Right;
        return width <= 0 ? last : (int)Math.Round(Math.Clamp(first + (x - Left) * (last - first) / width, first, last));
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>The label at the right end of the years: "2025", or "2026 so far", which also says what the hollow ring is.</summary>
    internal string LastYearLabel => Points is { Count: > 0 } p ? p[^1].Year.ToString(CultureInfo.InvariantCulture) + (p[^1].IsPartial ? " so far" : "") : "";

    /// <summary>The middle of the small ring left of that label, the same as the year in progress has on the line; null without one.</summary>
    internal Point? KeyPlace { get; private set; }

    protected override void OnRender(DrawingContext dc)
    {
        KeyPlace = null;
        if (Points is not { Count: > 0 } points) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // so the mouse finds all of it
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Text(string s, Typeface face, double size, Brush brush) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dip);

        var range = Range();
        double right = ActualWidth - Right, bottom = ActualHeight - Bottom;
        // Every degree has a line and a label, or every other one where the labels would touch.
        int step = Y(0, range) - Y(1, range) >= LabelSize * 1.4 ? 1 : 2;
        for (int f = (int)range.Low; f <= range.High; f++)
        {
            if (f % step != 0) continue;
            double y = Math.Round(Y(f, range)) + 0.5;   // on whole pixels, so it is sharp
            dc.DrawLine(f == 0 ? Zero : Grid, new Point(Left, y), new Point(right, y));
            var label = Text(f == 0 ? "0" : (f > 0 ? "+" : "−") + Math.Abs(f).ToString(CultureInfo.InvariantCulture) + " °F", Face, LabelSize, TextBrush);
            dc.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }
        var firstYear = Text(points[0].Year.ToString(CultureInfo.InvariantCulture), Face, LabelSize, TextBrush);
        dc.DrawText(firstYear, new Point(Left, bottom + 2));
        if (points.Count > 1)
        {
            var lastYear = Text(LastYearLabel, Face, LabelSize, TextBrush);
            dc.DrawText(lastYear, new Point(ActualWidth - lastYear.Width, bottom + 2));
            if (points[^1].IsPartial)
            {
                var key = new Point(ActualWidth - lastYear.Width - 9, bottom + 3 + lastYear.Height / 2);
                dc.DrawEllipse(Card, PartYear, key, PartYearRadius, PartYearRadius);
                KeyPlace = key;
            }
        }

        Point At(ClimatePoint p) => new(X(p.Year), Y(Fahrenheit(p), range));
        var selected = points.FirstOrDefault(p => p.Year == SelectedYear);
        if (selected is not null)
        {
            double x = Math.Round(X(selected.Year)) + 0.5;
            dc.DrawLine(Guide, new Point(x, Top - 2), new Point(x, bottom));
        }

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            for (int i = 0; i < points.Count; i++)
            {
                // A missing year breaks the line: nothing is drawn where there is no value.
                if (i > 0 && points[i].Year == points[i - 1].Year + 1) g.LineTo(At(points[i]), isStroked: true, isSmoothJoin: true);
                else g.BeginFigure(At(points[i]), isFilled: false, isClosed: false);
            }
        }
        line.Freeze();
        dc.DrawGeometry(null, Line, line);
        if (selected is { IsPartial: false }) dc.DrawEllipse(Brushes.White, Ring, At(selected), DotRadius, DotRadius);
        if (selected is { IsPartial: true }) dc.DrawEllipse(Card, SelectedRing, At(selected), 5.5, 5.5);
        else if (points[^1].IsPartial) dc.DrawEllipse(Card, PartYear, At(points[^1]), PartYearRadius, PartYearRadius);

        if (selected is null) return;
        string difference = TemperatureText.Difference(selected.Celsius);
        var value = Text(difference[..difference.IndexOf(" (", StringComparison.Ordinal)], Bold, ValueSize, Brushes.White);
        dc.DrawText(value, new Point(Math.Clamp(X(selected.Year) - value.Width / 2, Left, ActualWidth - value.Width), 0));
    }

    // ---------------------------------------------------------------- choosing a year

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Points is not { Count: > 0 }) return;
        CaptureMouse();
        Choose(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured) Choose(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    /// <summary>Shows the year at a place across the graph.</summary>
    internal void Choose(double x) => SetCurrentValue(SelectedYearProperty, YearAt(x));   // leaves the binding in place

    private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen Frozen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }
}
