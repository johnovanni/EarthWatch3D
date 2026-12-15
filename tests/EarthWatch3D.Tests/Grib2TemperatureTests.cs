using System.Globalization;
using System.IO;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Gfs;
using Xunit.Abstractions;

namespace EarthWatch3D.Tests;

public class Grib2TemperatureTests(ITestOutputHelper output)
{
    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);

    private static byte[] Message() => File.ReadAllBytes(Sample("gfs_t2m.grib2"));

    /// <summary>Start of section <paramref name="number"/> in the message (0-based index of its first octet).</summary>
    private static int SectionStart(byte[] g, int number)
    {
        var p = 16;
        while (p + 5 <= g.Length)
        {
            if (g[p + 4] == number) return p;
            p += (g[p] << 24) | (g[p + 1] << 16) | (g[p + 2] << 8) | g[p + 3];
        }
        throw new InvalidOperationException($"No section {number}.");
    }

    /// <summary>Copy with octet <paramref name="octet"/> (1-based within the section, as in the WMO tables) set to <paramref name="value"/>.</summary>
    private static byte[] With(int section, int octet, byte value)
    {
        var g = Message();
        g[SectionStart(g, section) + octet - 1] = value;
        return g;
    }

    [Fact]
    public void MatchesEccodes()
    {
        var map = Grib2Temperature.Read(Message());
        var grid = map.Grid;
        Assert.Equal(1440, grid.Width);
        Assert.Equal(721, grid.Height);

        var rows = File.ReadAllLines(Sample("gfs_t2m.csv")).Skip(1).ToArray();
        Assert.Equal(200, rows.Length);
        foreach (var row in rows)
        {
            var c = row.Split(',');
            var lat = double.Parse(c[0], CultureInfo.InvariantCulture);
            var lon = double.Parse(c[1], CultureInfo.InvariantCulture);
            var expected = double.Parse(c[2], CultureInfo.InvariantCulture);
            Assert.InRange(grid.Nearest(lat, lon) - expected, -0.001, 0.001);
        }

        double min = double.MaxValue, max = double.MinValue;
        for (var r = 0; r < grid.Height; r++)
            for (var col = 0; col < grid.Width; col++)
            {
                var v = grid.Nearest(90 - r * 0.25, col * 0.25);
                Assert.False(double.IsNaN(v));
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
        Assert.Equal(-52.0, Math.Round(min, 1));
        Assert.Equal(41.7, Math.Round(max, 1));
    }

    [Fact]
    public void ReadsItsTimes()
    {
        var map = Grib2Temperature.Read(Message());
        Assert.Equal(new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc), map.RunUtc);
        Assert.Equal(new DateTime(2026, 12, 15, 19, 0, 0, DateTimeKind.Utc), map.ValidUtc);
        Assert.Equal(DateTimeKind.Utc, map.RunUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, map.ValidUtc.Kind);
    }

    public static TheoryData<string, int, int, byte> Changes => new()
    {
        { "discipline", 0, 7, 1 },           // section 0: the indicator section
        { "category", 4, 10, 1 },
        { "number", 4, 11, 1 },
        { "product template", 4, 9, 8 },
        { "time unit", 4, 18, 0 },
        { "surface type", 4, 23, 100 },
        { "surface scale factor", 4, 24, 1 },
        { "surface value", 4, 28, 10 },
        { "grid template", 3, 14, 10 },
        { "grid width", 3, 33, 161 },
        { "grid height", 3, 37, 210 },
        { "first latitude", 3, 47, 4 },
        { "first longitude", 3, 54, 1 },
        { "step", 3, 69, 0 },
        { "scan mode", 3, 72, 64 },
        { "data template", 5, 11, 2 },
        { "missing-value octet", 5, 23, 1 },
        { "bitmap octet", 6, 6, 0 },
    };

    [Theory, MemberData(nameof(Changes))]
    public void RefusesOtherContent(string what, int section, int octet, byte value)
    {
        var g = Message();
        var at = section == 0 ? octet - 1 : SectionStart(g, section) + octet - 1;
        Assert.NotEqual(value, g[at]); // the change must really change something
        g[at] = value;
        var ex = Record.Exception(() => Grib2Temperature.Read(g));
        Assert.True(ex is FormatException, $"{what}: {ex?.ToString() ?? "no exception"}");
    }

    [Fact]
    public void RefusesAMessageCutShort()
    {
        var g = Message();
        for (var i = 0; i < 100; i++)
        {
            var cut = (int)((long)g.Length * i / 100);
            var part = g.AsSpan(0, cut).ToArray();
            Assert.Throws<FormatException>(() => Grib2Temperature.Read(part));
        }
        Assert.Throws<FormatException>(() => Grib2Temperature.Read(g.AsSpan(0, g.Length - 1).ToArray()));
    }

    [Fact]
    public void RefusesDamagedGroupTablesWithoutAnythingElse()
    {
        // Flip octets of the section 5 description and the start of section 7: the result is either a map or
        // a FormatException, never another exception type and never a huge allocation.
        var good = Message();
        var s5 = SectionStart(good, 5);
        var s7 = SectionStart(good, 7);
        var sites = Enumerable.Range(s5 + 11, 38).Concat(Enumerable.Range(s7 + 5, 40));
        foreach (var at in sites)
            foreach (var v in new byte[] { 0, 1, 0x7F, 0x80, 0xFF })
            {
                var g = (byte[])good.Clone();
                g[at] = v;
                try { Grib2Temperature.Read(g); }
                catch (FormatException) { }
            }
    }

    [Fact]
    public void RefusesNonsense()
    {
        Assert.Throws<FormatException>(() => Grib2Temperature.Read(Array.Empty<byte>()));
        Assert.Throws<FormatException>(() => Grib2Temperature.Read(new byte[2000]));
        Assert.Throws<ArgumentNullException>(() => Grib2Temperature.Read(null!));
    }

    [Fact]
    [Trait("Category", "Perf")]
    public void DecodesQuickly()
    {
        var g = Message();
        Grib2Temperature.Read(g); // warm up
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10; i++) Grib2Temperature.Read(g);
        sw.Stop();
        output.WriteLine($"{sw.Elapsed.TotalMilliseconds / 10:F1} ms a map");
        Assert.True(sw.Elapsed.TotalMilliseconds / 10 < 100, $"{sw.Elapsed.TotalMilliseconds / 10:F1} ms a map");
    }
}
