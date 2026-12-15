using EarthWatch3D.Core.Temperature;

namespace EarthWatch3D.Tests;

public class ColorScaleTests
{
    private static uint Rgb(int r, int g, int b) => 0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b;

    public static TheoryData<double, int, int, int> NowStops => new()
    {
        { -40, 120, 60, 160 }, { -25, 60, 60, 180 }, { -10, 50, 130, 215 }, { 0, 170, 220, 240 },
        { 10, 90, 185, 120 }, { 20, 245, 225, 100 }, { 30, 240, 130, 40 }, { 40, 190, 25, 30 }, { 50, 90, 0, 40 },
    };

    public static TheoryData<double, int, int, int> ClimateStops => new()
    {
        { -4, 5, 48, 97 }, { -2, 67, 147, 195 }, { -0.5, 209, 229, 240 }, { 0, 250, 250, 250 },
        { 0.5, 253, 219, 199 }, { 2, 214, 96, 77 }, { 4, 103, 0, 31 },
    };

    [Theory, MemberData(nameof(NowStops))]
    public void NowStopsReturnTheirColor(double v, int r, int g, int b) => Assert.Equal(Rgb(r, g, b), ColorScale.Now.Argb(v));

    [Theory, MemberData(nameof(ClimateStops))]
    public void ClimateStopsReturnTheirColor(double v, int r, int g, int b) => Assert.Equal(Rgb(r, g, b), ColorScale.Climate.Argb(v));

    [Fact]
    public void MidpointIsBetweenNeighbors()
    {
        // 0 C = 170,220,240 and 10 C = 90,185,120; 202.5 rounds to 203.
        Assert.Equal(Rgb(130, 203, 180), ColorScale.Now.Argb(5));
    }

    [Fact]
    public void ClampsAtEnds()
    {
        Assert.Equal(ColorScale.Now.Argb(50), ColorScale.Now.Argb(60));
        Assert.Equal(ColorScale.Now.Argb(-40), ColorScale.Now.Argb(-90));
        Assert.Equal(ColorScale.Climate.Argb(4), ColorScale.Climate.Argb(9));
        Assert.Equal(ColorScale.Climate.Argb(-4), ColorScale.Climate.Argb(-9));
        Assert.Equal(ColorScale.Now.Argb(50), ColorScale.Now.Argb(double.PositiveInfinity));
    }

    [Fact]
    public void NanIsGray() => Assert.Equal(0xFF787878u, ColorScale.Now.Argb(double.NaN));

    [Fact]
    public void RangeProperties()
    {
        Assert.Equal(-40, ColorScale.Now.Min);
        Assert.Equal(50, ColorScale.Now.Max);
        Assert.Equal(-4, ColorScale.Climate.Min);
        Assert.Equal(4, ColorScale.Climate.Max);
    }
}
