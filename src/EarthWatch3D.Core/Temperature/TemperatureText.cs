using System.Globalization;

namespace EarthWatch3D.Core.Temperature;

/// <summary>Wording for temperatures: °F first, then °C in parentheses, with a true minus sign (U+2212).</summary>
public static class TemperatureText
{
    /// <summary>A temperature in °C, such as "41 °F (5 °C)". A value that rounds to zero has no sign.</summary>
    public static string Reading(double celsius) =>
        Whole(celsius * 1.8 + 32) + " °F (" + Whole(celsius) + " °C)";

    /// <summary>A difference in °C (scaled by 1.8 only), such as "+1.8 °F (+1.0 °C)". A value that rounds to zero has no sign.</summary>
    public static string Difference(double celsius) =>
        Signed(celsius * 1.8) + " °F (" + Signed(celsius) + " °C)";

    private static string Whole(double v)
    {
        var r = Math.Round(v, MidpointRounding.AwayFromZero);
        return r == 0 ? "0" : Minus(r.ToString("0", CultureInfo.InvariantCulture));
    }

    private static string Signed(double v)
    {
        var r = Math.Round(v, 1, MidpointRounding.AwayFromZero);
        if (r == 0) return "0.0";
        var s = Math.Abs(r).ToString("0.0", CultureInfo.InvariantCulture);
        return (r > 0 ? "+" : "−") + s;
    }

    private static string Minus(string s) => s.Replace('-', '−');
}
