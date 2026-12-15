namespace EarthWatch3D.Core.Temperature;

/// <summary>
/// A global grid of values. Value (row, column) sits at latitude <c>firstLat + row * latStep</c> and
/// longitude <c>firstLon + column * lonStep</c>; NaN means no data. Longitude wraps. Immutable and safe
/// to read from several threads; the lookups do not allocate.
/// </summary>
public sealed class ScalarGrid
{
    private readonly int _width, _height;
    private readonly double _firstLat, _latStep, _firstLon, _lonStep;
    private readonly float[] _values;

    /// <summary>Wraps <paramref name="values"/> (not copied), stored in rows starting at <paramref name="firstLat"/>.</summary>
    public ScalarGrid(int width, int height, double firstLat, double latStep, double firstLon, double lonStep, float[] values)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != width * height) throw new ArgumentException("Value count does not match width x height.", nameof(values));
        if (latStep == 0 || lonStep == 0) throw new ArgumentOutOfRangeException(nameof(latStep), "Steps must not be zero.");
        _width = width; _height = height;
        _firstLat = firstLat; _latStep = latStep; _firstLon = firstLon; _lonStep = lonStep;
        _values = values;
    }

    /// <summary>Number of columns.</summary>
    public int Width => _width;

    /// <summary>Number of rows.</summary>
    public int Height => _height;

    /// <summary>The value of the nearest cell center (NaN if it has no data). Latitudes past the ends use the end row.</summary>
    public double Nearest(double latDeg, double lonDeg)
    {
        if (double.IsNaN(latDeg) || double.IsNaN(lonDeg)) return double.NaN;
        var row = ClampRow(Math.Floor((latDeg - _firstLat) / _latStep + 0.5));
        var col = WrapColumn(Math.Floor((lonDeg - _firstLon) / _lonStep + 0.5));
        return _values[row * _width + col];
    }

    /// <summary>Bilinear value; if any of the four neighbors has no data, the same as <see cref="Nearest"/>.</summary>
    public double Smooth(double latDeg, double lonDeg)
    {
        if (double.IsNaN(latDeg) || double.IsNaN(lonDeg)) return double.NaN;
        var y = (latDeg - _firstLat) / _latStep;
        y = Math.Min(Math.Max(y, 0), _height - 1);
        var y0 = (int)y;
        var y1 = Math.Min(y0 + 1, _height - 1);
        var fy = y - y0;

        var x = (lonDeg - _firstLon) / _lonStep;
        var xf = Math.Floor(x);
        var fx = x - xf;
        var x0 = WrapColumn(xf);
        var x1 = x0 + 1 == _width ? 0 : x0 + 1;

        float a = _values[y0 * _width + x0], b = _values[y0 * _width + x1];
        float c = _values[y1 * _width + x0], d = _values[y1 * _width + x1];
        if (float.IsNaN(a) || float.IsNaN(b) || float.IsNaN(c) || float.IsNaN(d)) return Nearest(latDeg, lonDeg);
        var top = a + (b - a) * fx;
        var bottom = c + (d - c) * fx;
        return top + (bottom - top) * fy;
    }

    private int ClampRow(double row) => row < 0 ? 0 : row > _height - 1 ? _height - 1 : (int)row;

    private int WrapColumn(double col)
    {
        var m = col - Math.Floor(col / _width) * _width;
        var i = (int)m;
        return i >= _width ? i - _width : i < 0 ? 0 : i;
    }
}
