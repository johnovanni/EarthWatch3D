using System.Windows.Media.Media3D;
using AstroCore.Earth;
using EarthWatch3D.App.Rendering;
using GlobeCore.Geo;

namespace EarthWatch3D.Tests;

/// <summary>The forecast track always shows as dashes: a solid line means where a storm has been (EW-005).</summary>
public class ForecastLineTests
{
    private const double Radius = 1.003;
    private static readonly GeoPosition Bertrand = new(-21.4, 67.92);

    private static GeoLine Line(params (double Lon, double Lat)[] p) => new([.. p.Select(q => new GeoPosition(q.Lat, q.Lon))]);

    /// <summary>The forecast of BERTRAND-27 as GDACS sent it on 2026-12-16 (episode 56): the last two legs come first.</summary>
    private static readonly GeoLine[] BertrandPieces =
    [
        Line((69.04, -21.28), (69.5, -20.68)), Line((69.5, -20.68), (69.67, -19.79)),
        Line((67.92, -21.4), (68.43, -21.39)), Line((68.43, -21.39), (69.04, -21.28)),
    ];

    private static double Deg(Point3D a, Point3D b) => Vector3D.AngleBetween((Vector3D)a, (Vector3D)b);
    private static double Length(IReadOnlyList<Point3D> path) => path.Zip(path.Skip(1), Deg).Sum();
    private static Point3D At(GeoPosition p) { var u = p.ToUnitVector(); return new(u.X * Radius, u.Y * Radius, u.Z * Radius); }
    private static double[] Gaps(IReadOnlyList<IReadOnlyList<Point3D>> dashes) => [.. dashes.Zip(dashes.Skip(1), (a, b) => Deg(a[^1], b[0]))];

    [Fact]
    public void AShortForecastInPiecesOutOfOrderShowsAsDashes()
    {
        var dashes = ForecastLine.Dashes(BertrandPieces, Bertrand, Radius);

        Assert.Equal(4, dashes.Count);
        Assert.All(dashes, d => Assert.Equal(0.45, Length(d), 0.01));
        Assert.All(Gaps(dashes), g => Assert.InRange(g, 0.2, 0.31));   // straight across, so a little less at a bend
        Assert.Equal(0, Deg(At(Bertrand), dashes[0][0]), 1e-6);        // from the storm...
        Assert.Equal(0, Deg(At(new(-19.79, 69.67)), dashes[^1][^1]), 1e-6);   // ...to the end of the forecast
    }

    [Fact]
    public void TheOrderAndDirectionOfThePiecesDoNotMatter()
    {
        var expected = ForecastLine.Dashes([Line((67.92, -21.4), (68.43, -21.39), (69.04, -21.28), (69.5, -20.68), (69.67, -19.79))], Bertrand, Radius);
        int[][] orders = [[0, 1, 2, 3], [3, 1, 0, 2], [2, 0, 3, 1], [1, 3, 2, 0]];
        foreach (var order in orders)
            for (int reversed = 0; reversed < 16; reversed++)
            {
                var pieces = order.Select(i => (reversed & (1 << i)) == 0 ? BertrandPieces[i]
                    : new GeoLine([.. BertrandPieces[i].Points.Reverse()])).ToList();
                var dashes = ForecastLine.Dashes(pieces, Bertrand, Radius);
                Assert.Equal(expected.Count, dashes.Count);
                for (int i = 0; i < expected.Count; i++)
                {
                    Assert.Equal(0, Deg(expected[i][0], dashes[i][0]), 1e-5);
                    Assert.Equal(0, Deg(expected[i][^1], dashes[i][^1]), 1e-5);
                }
            }
    }

    [Fact]
    public void ALongForecastKeepsItsDashes()
    {
        var dashes = ForecastLine.Dashes([Line((0, 0), (20, 0))], new(0, 0), Radius);
        Assert.Equal(8, dashes.Count);
        Assert.All(dashes, d => Assert.Equal(1.5, Length(d), 1e-6));
        Assert.All(Gaps(dashes), g => Assert.Equal(1.0, g, 1e-6));
    }

    /// <summary>PENA-26 in the sample file: cut at the date line, the piece beyond it running back toward the storm.</summary>
    [Fact]
    public void AForecastAcrossTheDateLineIsOneLine()
    {
        GeoLine[] pieces =
        [
            Line((-175.7, 10.5), (-178.7, 10.8)), Line((178.4, 10.9), (180, 10.8448)), Line((-180, 10.8448), (-178.7, 10.8)),
            Line((-167.7, 9.9), (-169.6, 10.0)), Line((-169.6, 10.0), (-172.6, 10.2)), Line((-172.6, 10.2), (-175.7, 10.5)),
        ];
        var dashes = ForecastLine.Dashes(pieces, new(9.9, -167.7), Radius);
        Assert.Equal(0, Deg(At(new(9.9, -167.7)), dashes[0][0]), 1e-6);
        Assert.All(dashes.SkipLast(1), d => Assert.Equal(1.5, Length(d), 1e-3));
        Assert.All(Gaps(dashes), g => Assert.Equal(1.0, g, 1e-2));
    }

    /// <summary>NHC's track file holds the forecast line twice, and for a long forecast once to 3 days and once to 5.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(4)]
    public void ALineSentTwiceKeepsItsGaps(int pointsInTheSecond)
    {
        (double, double)[] pena = [(-167.7, 9.9), (-169.6, 10.0), (-172.6, 10.2), (-175.7, 10.5), (-178.7, 10.8), (178.4, 10.9)];
        var storm = new GeoPosition(9.9, -167.7);
        var once = ForecastLine.Dashes([Line(pena)], storm, Radius);
        foreach (GeoLine[] sent in new GeoLine[][] { [Line(pena), Line(pena[..pointsInTheSecond])], [Line(pena[..pointsInTheSecond]), Line(pena)] })
        {
            var dashes = ForecastLine.Dashes(sent, storm, Radius);
            Assert.Equal(once.Count, dashes.Count);
            Assert.Equal(once.Sum(Length), dashes.Sum(Length), 1e-6);
            Assert.All(Gaps(dashes), g => Assert.Equal(1.0, g, 1e-2));
        }
    }

    [Fact]
    public void PiecesThatDoNotMeetAreNotJoined()
    {
        var dashes = ForecastLine.Dashes([Line((0, 0), (10, 0)), Line((30, 0), (40, 0))], new(0, 0), Radius);
        Assert.Equal(20 - 2 * 4, dashes.Sum(Length), 1e-6);   // two lines of 10 degrees, each with 4 gaps of 1
        Assert.DoesNotContain(dashes, d => d.Any(p => Deg(At(new(0, 20)), p) < 9.9));
    }

    [Fact]
    public void NothingToDrawGivesNoDashes()
    {
        Assert.Empty(ForecastLine.Dashes([], Bertrand, Radius));
        Assert.Empty(ForecastLine.Dashes([Line((5, 5), (5, 5))], Bertrand, Radius));
    }
}
