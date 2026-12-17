using EarthWatch3D.Core.Temperature;

namespace EarthWatch3D.Tests;

public class ScalarGridTests
{
    // 4 columns (lon 0, 90, 180, 270) x 3 rows (lat 90, 0, -90).
    private static ScalarGrid Small(float[]? values = null) => new(4, 3, 90, -90, 0, 90,
        values ?? new float[] { 1, 2, 3, 4, 10, 20, 30, 40, 100, 200, 300, 400 });

    [Fact]
    public void LongitudeWrapsBothConventions()
    {
        var g = Small();
        Assert.Equal(g.Nearest(0, 270), g.Nearest(0, -90));
        Assert.Equal(40, g.Nearest(0, -90));
        Assert.Equal(g.Nearest(0, 180), g.Nearest(0, -180));
        Assert.Equal(30, g.Nearest(0, 180));
        Assert.Equal(g.Smooth(0, 180), g.Smooth(0, -180));
    }

    [Fact]
    public void SmoothAcrossTheSeamIsTheMean()
    {
        var g = Small();
        Assert.Equal((40 + 10) / 2.0, g.Smooth(0, 315), 6);
        Assert.Equal((40 + 10) / 2.0, g.Smooth(0, -45), 6);
    }

    [Fact]
    public void PolesDoNotThrowAndUseEdgeRows()
    {
        var g = Small();
        Assert.Equal(1, g.Nearest(90, 0));
        Assert.Equal(1, g.Smooth(90, 0));
        Assert.Equal(100, g.Nearest(-90, 0));
        Assert.Equal(100, g.Smooth(-90, 0));
        Assert.Equal(1, g.Smooth(95, 0));
        Assert.Equal(100, g.Nearest(-120, 360));
        Assert.Equal(1, g.Smooth(90, 359.999), 3);
    }

    [Fact]
    public void SmoothBesideNanIsNearest()
    {
        var v = new float[] { 1, 2, 3, 4, 10, float.NaN, 30, 40, 100, 200, 300, 400 };
        var g = Small(v);
        Assert.Equal(g.Nearest(10, 80), g.Smooth(10, 80));
        Assert.True(double.IsNaN(g.Smooth(0, 90)));
        Assert.True(double.IsNaN(g.Nearest(0, 90)));
    }

    [Fact]
    public void CellCenteredGridCorners()
    {
        var v = new float[180 * 90];
        v[0] = 7;
        v[^1] = 9;
        var g = new ScalarGrid(180, 90, -89, 2, -179, 2, v);
        Assert.Equal(7, g.Nearest(-90, -180));
        Assert.Equal(9, g.Nearest(90, 179.9));
        Assert.Contains(g.Nearest(90, 180), new[] { 0.0, 9.0 }); // exactly on the edge: either neighbor
    }

    [Fact]
    public void EdgeLongitudeNeverOutOfRange()
    {
        var v = new float[180 * 90];
        for (var i = 0; i < v.Length; i++) v[i] = i;
        var g = new ScalarGrid(180, 90, -89, 2, -179, 2, v);
        foreach (var lon in new[] { -180.0, -178.0, 0, 178, 180, 360, -360 })
            for (var lat = -90; lat <= 90; lat += 30)
            {
                Assert.False(double.IsNaN(g.Nearest(lat, lon)));
                Assert.False(double.IsNaN(g.Smooth(lat, lon)));
            }
    }

    [Fact]
    public void NoaaStyleGridWorks()
    {
        var v = new float[1440 * 721];
        v[0] = 5;
        v[^1] = 6;
        var g = new ScalarGrid(1440, 721, 90, -0.25, 0, 0.25, v);
        Assert.Equal(5, g.Nearest(90, 0));
        Assert.Equal(5, g.Nearest(90, 360));
        Assert.Equal(6, g.Nearest(-90, 359.75));
        Assert.Equal(6, g.Nearest(-90, -0.25));
    }
}
