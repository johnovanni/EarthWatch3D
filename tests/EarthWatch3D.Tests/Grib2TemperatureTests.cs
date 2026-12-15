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

    /// <summary>The refusal must come from one of the decoder's own checks, not from the catch-all around it.</summary>
    private static void AssertRefusedByAGuard(byte[] g, string why, string? messagePart = null)
    {
        var ex = Record.Exception(() => Grib2Temperature.Read(g));
        var fe = Assert.IsType<FormatException>(ex);
        Assert.True(fe.InnerException is null, $"{why}: caught by the catch-all ({fe.InnerException?.GetType().Name}), not by a check");
        if (messagePart != null) Assert.Contains(messagePart, fe.Message);
    }

    private static void Put32(byte[] g, int section, int octet, uint value)
    {
        var at = SectionStart(g, section) + octet - 1;
        g[at] = (byte)(value >> 24); g[at + 1] = (byte)(value >> 16); g[at + 2] = (byte)(value >> 8); g[at + 3] = (byte)value;
    }

    [Fact]
    public void RefusesAMessageCutShortWithItsLengthRewritten()
    {
        // With the total length in section 0 made to agree with the cut, only the per-section checks can refuse it.
        var g = Message();
        for (var i = 1; i < 100; i++)
        {
            var cut = (int)((long)g.Length * i / 100);
            var part = g.AsSpan(0, cut).ToArray();
            if (cut >= 16) System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(part.AsSpan(8, 8), (ulong)cut);
            AssertRefusedByAGuard(part, $"cut at {cut}");
        }
    }

    [Theory]
    [InlineData(0u, "number of groups")]
    [InlineData(1_038_241u, "number of groups")]
    [InlineData(uint.MaxValue, "number of groups")]
    public void RefusesAGroupCountOutOfRange(uint groups, string message)
    {
        var g = Message();
        Put32(g, 5, 32, groups);
        AssertRefusedByAGuard(g, $"{groups} groups", message);
    }

    [Fact]
    public void RefusesGroupLengthsThatDoNotAddUp()
    {
        var g = Message();
        var s5 = SectionStart(g, 5);
        var last = (uint)((g[s5 + 42] << 24) | (g[s5 + 43] << 16) | (g[s5 + 44] << 8) | g[s5 + 45]);
        Put32(g, 5, 43, last + 1);
        AssertRefusedByAGuard(g, "last group one point too long", "do not add up");
        Put32(g, 5, 43, last - 1);
        AssertRefusedByAGuard(g, "last group one point too short", "do not add up");
        Put32(g, 5, 43, uint.MaxValue);
        AssertRefusedByAGuard(g, "last group claims 4 billion points");
    }

    /// <summary>The sample with every value raised by <paramref name="degrees"/> (the reference value of section 5, octets 12-15).</summary>
    private static byte[] Warmer(double degrees)
    {
        var g = Message();
        var at = SectionStart(g, 5) + 11;
        var decimalScale = g[SectionStart(g, 5) + 18];
        var reference = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(g.AsSpan(at, 4));
        System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(g.AsSpan(at, 4), (float)(reference + degrees * Math.Pow(10, decimalScale)));
        return g;
    }

    [Theory]
    [InlineData(34)]    // the sample's warmest, 41.7, becomes 75.7
    [InlineData(-59)]   // and its coldest, -52.0, becomes -111.0
    [InlineData(1e9)]
    public void RefusesAMapWithATemperatureNoPlaceOnEarthHas(double degrees) =>
        AssertRefusedByAGuard(Warmer(degrees), $"{degrees} degrees warmer", "outside");

    [Theory, InlineData(33), InlineData(-57)]
    public void AcceptsAnythingInsideTheGenerousRange(double degrees)
    {
        var grid = Grib2Temperature.Read(Warmer(degrees)).Grid;
        double max = Enumerable.Range(0, 721).Max(r => Enumerable.Range(0, 1440).Max(c => grid.Nearest(90 - r * 0.25, c * 0.25)));
        Assert.Equal(41.7 + degrees, max, 0.1);
    }

    [Fact]
    public void RefusesAValueTooLargeForAFloat()
    {
        // 3e38 times 10^30 is a finite double, but infinity as the float that is kept.
        var g = Message();
        var s5 = SectionStart(g, 5);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(g.AsSpan(s5 + 11, 4), 3e38f);
        (g[s5 + 17], g[s5 + 18]) = (0x80, 30);   // decimal scale -30
        AssertRefusedByAGuard(g, "infinite as a float", "outside");
    }

    [Fact]
    public void RefusesTablesLargerThanTheDataSection()
    {
        // Claims of more groups or wider fields than the bytes can hold: refused by the length checks.
        var g = Message();
        Put32(g, 5, 32, 1_038_240);          // as many groups as points ...
        g[SectionStart(g, 5) + 19] = 32;     // ... each with a 32-bit reference: 4 MB of table in 0.88 MB
        AssertRefusedByAGuard(g, "tables larger than the section", "too short");
    }

    [Fact]
    public void RefusesValuesLargerThanTheDataSection()
    {
        // Tables and lengths stay valid, but the groups are wider than the bytes can hold.
        var g = Message();
        var at = SectionStart(g, 5) + 35;    // octet 36: reference added to every group width
        g[at] += 8;
        AssertRefusedByAGuard(g, "wider groups", "too short");
    }

    [Fact]
    public void RefusesGroupsWiderThan32Bits()
    {
        var g = Message();
        g[SectionStart(g, 5) + 35] = 32;     // octet 36: every group is at least 32 bits wide, the widest more
        AssertRefusedByAGuard(g, "groups over 32 bits", "wider than 32");
    }

    [Fact]
    public void ClaimsOfHugeCountsDoNotAllocateHugeMemory()
    {
        // A real decode needs about 14 MB (long and float per point, plus the group tables). Claims of more must
        // not grow it: no table or array is sized from an unchecked number.
        var claims = new List<byte[]>();
        var g = Message(); Put32(g, 5, 32, 1_038_240); g[SectionStart(g, 5) + 19] = 32; claims.Add(g);
        g = Message(); Put32(g, 5, 32, uint.MaxValue); claims.Add(g);
        g = Message(); Put32(g, 5, 43, uint.MaxValue); claims.Add(g);
        g = Message(); Put32(g, 5, 38, uint.MaxValue); g[SectionStart(g, 5) + 41] = 255; claims.Add(g);
        g = Message(); Put32(g, 7, 1, uint.MaxValue); claims.Add(g);
        foreach (var claim in claims)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<FormatException>(() => Grib2Temperature.Read(claim));
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(used < 20_000_000, $"{used:N0} bytes allocated for a refused message");
        }
    }

    [Fact]
    public void DamagedDescriptionsGiveAMapOrACheckedRefusalOnly()
    {
        // Flip octets of the section 5 description and the start of section 7. Each result is a map or a
        // refusal by a check (no inner exception, so never the catch-all). All 390 together take about 15 s in a debug
        // build; the 60 s limit is there for a loop that runs away, not to time a single one.
        var good = Message();
        var s5 = SectionStart(good, 5);
        var s7 = SectionStart(good, 7);
        var sites = Enumerable.Range(s5 + 11, 38).Concat(Enumerable.Range(s7 + 5, 40));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var refused = 0;
        foreach (var at in sites)
            foreach (var v in new byte[] { 0, 1, 0x7F, 0x80, 0xFF })
            {
                var g = (byte[])good.Clone();
                g[at] = v;
                var before = GC.GetAllocatedBytesForCurrentThread();
                var ex = Record.Exception(() => Grib2Temperature.Read(g));
                Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 40_000_000, $"octet {at} = {v}: too much memory");
                if (ex == null) continue;
                refused++;
                var fe = Assert.IsType<FormatException>(ex);
                Assert.True(fe.InnerException is null, $"octet {at} = {v}: caught by the catch-all ({fe.InnerException?.GetType().Name})");
            }
        Assert.True(refused > 100);
        Assert.True(sw.Elapsed.TotalSeconds < 60, $"{sw.Elapsed.TotalSeconds:F1} s");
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
