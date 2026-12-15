namespace EarthWatch3D.Core.Temperature;

/// <summary>A color ramp from values (°C) to opaque colors. Immutable; safe from several threads and allocation-free.</summary>
public sealed class ColorScale
{
    private const uint NoDataColor = 0xFF787878;
    private readonly double[] _values;
    private readonly byte[] _r, _g, _b;

    private ColorScale(double[] values, byte[][] rgb)
    {
        _values = values;
        _r = new byte[values.Length]; _g = new byte[values.Length]; _b = new byte[values.Length];
        for (var i = 0; i < values.Length; i++) { _r[i] = rgb[i][0]; _g[i] = rgb[i][1]; _b[i] = rgb[i][2]; }
    }

    /// <summary>Lowest stop value.</summary>
    public double Min => _values[0];

    /// <summary>Highest stop value.</summary>
    public double Max => _values[^1];

    /// <summary>The values where one color ends and the next begins, lowest first; <see cref="Argb"/> is linear between them.</summary>
    public IReadOnlyList<double> Stops => Array.AsReadOnly(_values);

    /// <summary>Air temperature in °C.</summary>
    public static ColorScale Now { get; } = new(
        new double[] { -40, -25, -10, 0, 10, 20, 30, 40, 50 },
        new[]
        {
            new byte[] { 120, 60, 160 }, new byte[] { 60, 60, 180 }, new byte[] { 50, 130, 215 },
            new byte[] { 170, 220, 240 }, new byte[] { 90, 185, 120 }, new byte[] { 245, 225, 100 },
            new byte[] { 240, 130, 40 }, new byte[] { 190, 25, 30 }, new byte[] { 90, 0, 40 },
        });

    /// <summary>Difference from the 1951–1980 average in °C.</summary>
    public static ColorScale Climate { get; } = new(
        new double[] { -4, -2, -0.5, 0, 0.5, 2, 4 },
        new[]
        {
            new byte[] { 5, 48, 97 }, new byte[] { 67, 147, 195 }, new byte[] { 209, 229, 240 },
            new byte[] { 250, 250, 250 }, new byte[] { 253, 219, 199 }, new byte[] { 214, 96, 77 },
            new byte[] { 103, 0, 31 },
        });

    /// <summary>The color as 0xAARRGGBB (alpha 255). Linear in 8-bit RGB between stops, rounded half up; clamped at the ends; NaN is gray.</summary>
    public uint Argb(double value)
    {
        if (double.IsNaN(value)) return NoDataColor;
        var last = _values.Length - 1;
        int i;
        double t;
        if (value <= _values[0]) { i = 0; t = 0; }
        else if (value >= _values[last]) { i = last - 1; t = 1; }
        else
        {
            i = 0;
            while (value > _values[i + 1]) i++;
            t = (value - _values[i]) / (_values[i + 1] - _values[i]);
        }
        var r = Mix(_r[i], _r[i + 1], t);
        var g = Mix(_g[i], _g[i + 1], t);
        var b = Mix(_b[i], _b[i + 1], t);
        return 0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b;
    }

    private static int Mix(byte a, byte b, double t) => (int)Math.Floor(a + (b - a) * t + 0.5);
}
