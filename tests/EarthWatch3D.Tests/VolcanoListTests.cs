using EarthWatch3D.Core.Volcanoes;

namespace EarthWatch3D.Tests;

public sealed class VolcanoListTests
{
    [Fact]
    public void TheBundledListHasTheVolcanoes()
    {
        var list = VolcanoList.Bundled;
        Assert.True(list.Count >= 1200);
        var sitkin = list.Find(311120)!;
        Assert.Equal("Great Sitkin", sitkin.Name);
        Assert.Equal("United States", sitkin.Country);
        Assert.Equal(52.076, sitkin.Position.LatitudeDeg, 3);
        Assert.Equal(-176.13, sitkin.Position.LongitudeDeg, 3);
        Assert.Null(list.Find(1));
        Assert.StartsWith("Global Volcanism Program, ", list.Citation);
    }

    [Fact]
    public void ANameWithACommaSurvivesQuoting()
    {
        var v = VolcanoList.Bundled.Find(221010)!;
        Assert.Equal("Tair, Jebel at", v.Name);
        Assert.Equal("Yemen", v.Country);
        Assert.Equal(15.55, v.Position.LatitudeDeg, 2);
    }
}
