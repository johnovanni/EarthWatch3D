using System.Globalization;
using System.Windows;
using System.Windows.Media;
using EarthWatch3D.Core.Temperature;

namespace EarthWatch3D.App.Rendering;

/// <summary>One labeled place on a legend's bar.</summary>
/// <param name="Value">The value in °C.</param>
/// <param name="X">How far along the bar it is, in pixels.</param>
/// <param name="Fahrenheit">The label above the bar.</param>
/// <param name="Celsius">The label below it.</param>
public sealed record LegendTick(double Value, double X, string Fahrenheit, string Celsius);

/// <summary>
/// The color bar of the Temperature card, made from the same <see cref="ColorScale"/> that colors the globe, so the two
/// cannot differ. Immutable; the brush is frozen.
/// </summary>
public sealed class ColorLegend
{
    /// <summary>The bar's width on the card, in pixels.</summary>
    public const double BarWidth = 300;

    /// <summary>Air temperature: round °C values whose °F are whole numbers too, and both ends.</summary>
    public static ColorLegend Now { get; } = new(ColorScale.Now, [-40, -20, 0, 20, 40, 50], c => c * 1.8 + 32, Label, Label);

    /// <summary>Difference from the 1951–1980 average: with signs, and a difference converts by ×1.8 only.</summary>
    public static ColorLegend Climate { get; } = new(ColorScale.Climate, [-4, -3, -2, -1, 0, 1, 2, 3, 4], c => c * 1.8,
        SignedLabel, c => c == 0 ? "average" : SignedLabel(c));

    /// <summary>What both scales draw where there is no data.</summary>
    public static Brush NoDataBrush { get; } = MakeNoDataBrush();

    private static Brush MakeNoDataBrush()
    {
        var brush = new SolidColorBrush(ToColor(ColorScale.Climate.Argb(double.NaN)));
        brush.Freeze();
        return brush;
    }

    private ColorLegend(ColorScale scale, double[] ticks, Func<double, double> toFahrenheit, Func<double, string> fahrenheit, Func<double, string> celsius)
    {
        double Along(double value) => (value - scale.Min) / (scale.Max - scale.Min);
        Ticks = [.. ticks.Select(t => new LegendTick(t, Along(t) * BarWidth, fahrenheit(toFahrenheit(t)), celsius(t)))];

        // A stop at each of the scale's own, and at each label so that its color there is exact. Between stops WPF mixes
        // linearly in 8-bit RGB, as ColorScale does.
        var stops = scale.Stops.Concat(ticks).Distinct().Order().Select(v => new GradientStop(ToColor(scale.Argb(v)), Along(v)));
        Brush = new LinearGradientBrush(new GradientStopCollection(stops), new Point(0, 0), new Point(1, 0));
        Brush.Freeze();
    }

    public IReadOnlyList<LegendTick> Ticks { get; }

    /// <summary>The colors from the scale's lowest value (left) to its highest (right).</summary>
    public LinearGradientBrush Brush { get; }

    private static string Label(double value) => value.ToString("0.#", CultureInfo.InvariantCulture).Replace('-', '\u2212');

    private static string SignedLabel(double value) => (value > 0 ? "+" : "") + Label(value);

    private static Color ToColor(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}
