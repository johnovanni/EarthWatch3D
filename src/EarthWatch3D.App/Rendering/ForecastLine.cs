using System.Windows.Media.Media3D;
using AstroCore.Earth;
using GlobeCore.Geo;
using GlobeCore.Wpf.Rendering;

namespace EarthWatch3D.App.Rendering;

/// <summary>A storm's forecast track as dashes, so it never reads as the solid line of where the storm has been.</summary>
public static class ForecastLine
{
    /// <summary>Degrees of arc of a dash and of the gap after it, on a forecast long enough for <see cref="MinDashes"/> of them.</summary>
    public const double DashDeg = 1.5, GapDeg = 1.0;

    /// <summary>A shorter forecast (a slow storm) has its dashes and gaps shortened alike, so that this many fit.</summary>
    public const int MinDashes = 4;

    /// <summary>
    /// The dashes of the forecast whose <paramref name="pieces"/> are given, starting with a dash at the end nearest the
    /// <paramref name="storm"/>. GDACS sends one piece per leg, in any order, and cuts them at the date line;
    /// NHC sends the whole line twice, and only one of the two may be drawn, or the second could fill the first one's gaps.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Point3D>> Dashes(IReadOnlyList<GeoLine> pieces, GeoPosition storm, double radius)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        var u = storm.ToUnitVector();
        var start = new Point3D(u.X * radius, u.Y * radius, u.Z * radius);
        var dashes = new List<IReadOnlyList<Point3D>>();
        foreach (var path in Join(pieces, radius))
        {
            if ((path[^1] - start).LengthSquared < (path[0] - start).LengthSquared) path.Reverse();
            double lengthDeg = 0;
            for (int i = 1; i < path.Count; i++) lengthDeg += Vector3D.AngleBetween((Vector3D)path[i - 1], (Vector3D)path[i]);
            double scale = Math.Min(1, lengthDeg / (MinDashes * DashDeg + (MinDashes - 1) * GapDeg));
            dashes.AddRange(SphereLines.Dashes(path, DashDeg * scale, GapDeg * scale));
        }
        return dashes;
    }

    /// <summary>The pieces' legs, each once, as paths: joined wherever two ends meet, whatever their order and direction.</summary>
    private static List<List<Point3D>> Join(IReadOnlyList<GeoLine> pieces, double radius)
    {
        var paths = new List<List<Point3D>>();
        var drawn = new List<(Point3D A, Point3D B)>();
        foreach (var leg in pieces.SelectMany(p => p.Points.Zip(p.Points.Skip(1), (a, b) => new GeoLine([a, b]))))
        {
            List<Point3D> path = [.. SphereLines.Densify(leg, radius)];
            if (path.Count < 2) continue;
            var (a, b) = (path[0], path[^1]);
            if (drawn.Any(d => (Meet(d.A, a) && Meet(d.B, b)) || (Meet(d.A, b) && Meet(d.B, a)))) continue;
            drawn.Add((a, b));
            // A leg can close the gap between two paths, so keep looking until nothing more meets it.
            while (paths.FindIndex(p => Meet(p[0], path[0]) || Meet(p[0], path[^1]) || Meet(p[^1], path[0]) || Meet(p[^1], path[^1])) is >= 0 and var i)
            {
                var other = paths[i];
                paths.RemoveAt(i);
                if (!Meet(other[^1], path[0]) && !Meet(other[^1], path[^1])) other.Reverse();
                if (!Meet(other[^1], path[0])) path.Reverse();
                other.AddRange(path.Skip(1));
                path = other;
            }
            paths.Add(path);
        }
        return paths;

        static bool Meet(Point3D a, Point3D b) => (a - b).LengthSquared < 1e-18;
    }
}
