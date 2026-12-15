using EarthWatch3D.Core.Temperature;
using GlobeCore.Imaging;

namespace EarthWatch3D.App.Layers;

/// <summary>
/// A <see cref="ScalarGrid"/> drawn over the whole image in the colors of a <see cref="ColorScale"/>: each pixel is
/// exactly <see cref="ColorScale.Argb"/> of the grid's value at the pixel's center, opaque, also where there is no data
/// (gray). Each row is colored from the grid as it is composed, so no full-size image is kept. Immutable.
/// </summary>
/// <param name="smooth">True for values between the grid points (<see cref="ScalarGrid.Smooth(double, double)"/>), false for squares (<see cref="ScalarGrid.Nearest(double, double)"/>).</param>
/// <param name="width">The globe image's width.</param>
/// <param name="height">The globe image's height.</param>
public sealed class ScalarGridImageLayer(ScalarGrid grid, ColorScale scale, bool smooth, int width, int height, int order) : IImageLayer
{
    private readonly ScalarGrid _grid = grid ?? throw new ArgumentNullException(nameof(grid));
    private readonly ColorScale _scale = scale ?? throw new ArgumentNullException(nameof(scale));
    private readonly GridSpot[] _columns = LocateColumns(grid, width);   // per image column: its place on the grid

    public ImagePass Pass => ImagePass.Surface;
    public int Order { get; } = order;

    public void BlendRow(int y, Span<byte> bgraRow)
    {
        // A wrong size would put every value in the wrong place: refuse it (the composer then shows the plain image).
        if (bgraRow.Length != width * 4 || (uint)y >= (uint)height)
            throw new ArgumentException($"The layer is made for a {width}x{height} image.", nameof(bgraRow));
        var row = _grid.LocateLatitude(90.0 - (y + 0.5) * 180.0 / height);   // pixel centers, as in GlobeImageComposer
        double last = double.NaN;
        uint c = _scale.Argb(last);
        for (int x = 0, p = 0; x < width; x++, p += 4)
        {
            double value = smooth ? _grid.Smooth(row, _columns[x]) : _grid.Nearest(row, _columns[x]);
            if (!value.Equals(last)) c = _scale.Argb(last = value);   // a square is many pixels of one value (Equals: NaN equals NaN)
            bgraRow[p] = (byte)c;
            bgraRow[p + 1] = (byte)(c >> 8);
            bgraRow[p + 2] = (byte)(c >> 16);
            bgraRow[p + 3] = (byte)(c >> 24);
        }
    }

    private static GridSpot[] LocateColumns(ScalarGrid grid, int width)
    {
        var columns = new GridSpot[width];
        for (int x = 0; x < width; x++) columns[x] = grid.LocateLongitude(-180.0 + (x + 0.5) * 360.0 / width);
        return columns;
    }
}
