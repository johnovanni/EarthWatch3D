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
    public double Nearest(double latDeg, double lonDeg) =>
        double.IsNaN(latDeg) || double.IsNaN(lonDeg) ? double.NaN : Nearest(LocateLatitude(latDeg), LocateLongitude(lonDeg));

    /// <summary>Bilinear value; if any of the four neighbors has no data, the same as <see cref="Nearest(double, double)"/>.</summary>
    public double Smooth(double latDeg, double lonDeg) =>
        double.IsNaN(latDeg) || double.IsNaN(lonDeg) ? double.NaN : Smooth(LocateLatitude(latDeg), LocateLongitude(lonDeg));

    /// <summary>Where a latitude (not NaN) falls among the rows. For many lookups on one latitude: locate it once.</summary>
    public GridSpot LocateLatitude(double latDeg)
    {
        var y = (latDeg - _firstLat) / _latStep;
        var nearest = ClampRow(Math.Floor(y + 0.5));
        y = Math.Min(Math.Max(y, 0), _height - 1);
        var y0 = (int)y;
        return new GridSpot(nearest, y0, Math.Min(y0 + 1, _height - 1), y - y0);
    }

    /// <summary>Where a longitude (not NaN) falls among the columns. For many lookups on one longitude: locate it once.</summary>
    public GridSpot LocateLongitude(double lonDeg)
    {
        var x = (lonDeg - _firstLon) / _lonStep;
        var xf = Math.Floor(x);
        var x0 = WrapColumn(xf);
        return new GridSpot(WrapColumn(Math.Floor(x + 0.5)), x0, x0 + 1 == _width ? 0 : x0 + 1, x - xf);
    }

    /// <summary><see cref="Nearest(double, double)"/> for a place already located on this grid.</summary>
    public double Nearest(in GridSpot row, in GridSpot column) => _values[row.Nearest * _width + column.Nearest];

    /// <summary><see cref="Smooth(double, double)"/> for a place already located on this grid.</summary>
    public double Smooth(in GridSpot row, in GridSpot column)
    {
        int upper = row.Low * _width, lower = row.High * _width;
        float a = _values[upper + column.Low], b = _values[upper + column.High];
        float c = _values[lower + column.Low], d = _values[lower + column.High];
        if (float.IsNaN(a) || float.IsNaN(b) || float.IsNaN(c) || float.IsNaN(d)) return Nearest(row, column);
        var top = a + (b - a) * column.Fraction;
        var bottom = c + (d - c) * column.Fraction;
        return top + (bottom - top) * row.Fraction;
    }

    private int ClampRow(double row) => row < 0 ? 0 : row > _height - 1 ? _height - 1 : (int)row;

    private int WrapColumn(double col)
    {
        var m = col - Math.Floor(col / _width) * _width;
        var i = (int)m;
        return i >= _width ? i - _width : i < 0 ? 0 : i;
    }
}

/// <summary>A latitude or longitude on a <see cref="ScalarGrid"/>: the nearest row or column, and the two it lies between.</summary>
/// <param name="Fraction">How far from <paramref name="Low"/> toward <paramref name="High"/>, 0 to 1.</param>
public readonly record struct GridSpot(int Nearest, int Low, int High, double Fraction);
