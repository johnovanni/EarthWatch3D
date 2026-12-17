using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using EarthWatch3D.Core.Temperature;
using EarthWatch3D.Core.Temperature.Climate;
using Xunit.Abstractions;

namespace EarthWatch3D.Tests;

public class GistempTests(ITestOutputHelper output)
{
    private static string Sample(string f) => Path.Combine(AppContext.BaseDirectory, "Samples", f);

    private static byte[] Packed() => File.ReadAllBytes(Sample("gistemp_sample.nc.gz"));

    private static string Table() => File.ReadAllText(Sample("gistemp_global.csv"));

    private static byte[] Unpack(byte[] gz)
    {
        using var input = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }

    private static IReadOnlyList<ClimateYear> Real() => Gistemp.Read(Packed(), Table());

    private static ClimateYear Year(IReadOnlyList<ClimateYear> years, int year) => years.Single(y => y.Year == year);

    /// <summary>Area-weighted mean of a map (weights are the cosine of the latitude); gray squares are left out.</summary>
    private static double AreaMean(ScalarGrid g)
    {
        double sum = 0, weight = 0;
        for (var r = 0; r < g.Height; r++)
        {
            var w = Math.Cos((-89 + 2.0 * r) * Math.PI / 180);
            for (var c = 0; c < g.Width; c++)
            {
                var v = g.Nearest(-89 + 2.0 * r, -179 + 2.0 * c);
                if (double.IsNaN(v)) continue;
                sum += v * w;
                weight += w;
            }
        }
        return sum / weight;
    }

    private static double AreaShare(Func<int, int, bool> has)
    {
        double sum = 0, all = 0;
        for (var r = 0; r < 90; r++)
        {
            var w = Math.Cos((-89 + 2.0 * r) * Math.PI / 180);
            for (var c = 0; c < 180; c++)
            {
                all += w;
                if (has(r, c)) sum += w;
            }
        }
        return sum / all;
    }

    [Fact]
    public void MatchesNetCdf4()
    {
        var years = Real();
        var rows = File.ReadAllLines(Sample("gistemp_years.csv")).Skip(1).ToArray();
        Assert.Equal(200, rows.Length);
        var gray = 0;
        foreach (var row in rows)
        {
            var c = row.Split(',');
            var map = Year(years, int.Parse(c[0], CultureInfo.InvariantCulture)).Map;
            var lat = double.Parse(c[1], CultureInfo.InvariantCulture);
            var lon = double.Parse(c[2], CultureInfo.InvariantCulture);
            var actual = map.Nearest(lat, lon);
            if (c[3].Length == 0)
            {
                Assert.True(double.IsNaN(actual), $"{row}: expected a gray square, got {actual}");
                gray++;
            }
            else Assert.InRange(actual - double.Parse(c[3], CultureInfo.InvariantCulture), -0.005, 0.005);
        }
        Assert.InRange(gray, 20, 180); // the sample has both kinds
    }

    [Fact]
    public void MapsAre90By180WithTwoDegreeSquares()
    {
        var years = Real();
        Assert.Equal(new[] { 1880, 1881, 2025, 2026 }, years.Select(y => y.Year));
        foreach (var y in years)
        {
            Assert.Equal(180, y.Map.Width);
            Assert.Equal(90, y.Map.Height);
        }
        var m = Year(years, 2025).Map;
        Assert.Equal(m.Nearest(-89, -179), m.Nearest(-89.9, -179.9));
        Assert.Equal(m.Nearest(89, 179), m.Nearest(90, 180));
    }

    [Fact]
    public void AreaMeanOf2025IsNasasGlobalMean()
    {
        var y = Year(Real(), 2025);
        Assert.InRange(AreaMean(y.Map), 1.18, 1.20);
        Assert.NotNull(y.GlobalMeanC);
        Assert.InRange(y.GlobalMeanC!.Value, 1.18, 1.20);
        Assert.Equal(12, y.Months);
        Assert.Equal(12, y.LastMonth);
        Assert.False(y.IsPartial);
        Assert.Equal("2025", y.Label);
    }

    [Fact]
    public void In1880AboutFourFifthsOfTheGlobeHasAFullYear()
    {
        // The share of the area with all 12 months is measured on the raw values; the maps hold the 9-month rule.
        var file = Unpack(Packed());
        var nc = NetCdfClassic.Read(file);
        var temp = nc.Variables["tempanomaly"];   // the sample's first 12 months are 1880
        var full = new int[16200];
        for (var t = 0; t < 12; t++)
            for (var i = 0; i < 16200; i++)
                if (BinaryPrimitives.ReadInt16BigEndian(file.AsSpan((int)(temp.Begin + ((long)t * 16200 + i) * 2), 2)) != 32767) full[i]++;
        var twelve = AreaShare((r, c) => full[r * 180 + c] == 12);
        output.WriteLine($"1880: {100 * twelve:F1}% of the area has all 12 months");
        Assert.InRange(twelve, 0.81, 0.83);

        var map = Year(Real(), 1880).Map;
        var nine = AreaShare((r, c) => !double.IsNaN(map.Nearest(-89 + 2.0 * r, -179 + 2.0 * c)));
        output.WriteLine($"1880: {100 * nine:F1}% of the area has a value (9 of 12 months)");
        Assert.True(nine > twelve);
        Assert.Equal(AreaShare((r, c) => full[r * 180 + c] >= 9), nine, 12);
    }

    [Fact]
    public void ThePartYearIsLabeledAndAveragedFromTheTable()
    {
        var y = Year(Real(), 2026);
        Assert.Equal(11, y.Months);
        Assert.Equal(11, y.LastMonth);
        Assert.True(y.IsPartial);
        Assert.Equal("2026 so far (Jan–Nov)", y.Label);
        Assert.NotNull(y.GlobalMeanC);
        Assert.InRange(y.GlobalMeanC!.Value, 1.30, 1.32);
        Assert.InRange(AreaMean(y.Map), 1.2, 1.4);
    }

    [Fact]
    public void WorksForAnUnpackedFileToo()
    {
        var packed = Real();
        var plain = Gistemp.Read(Unpack(Packed()), Table());
        Assert.Equal(packed.Count, plain.Count);
        for (var i = 0; i < packed.Count; i++)
        {
            Assert.Equal(packed[i].Year, plain[i].Year);
            Assert.Equal(packed[i].GlobalMeanC, plain[i].GlobalMeanC);
            for (var r = 0; r < 90; r++)
                for (var c = 0; c < 180; c++)
                    Assert.Equal(packed[i].Map.Nearest(-89 + 2.0 * r, -179 + 2.0 * c), plain[i].Map.Nearest(-89 + 2.0 * r, -179 + 2.0 * c));
        }
    }

    // ---- Small files made here, to test the rules one at a time ----

    private static int Days(int year, int month) => (int)(new DateTime(year, month, 15) - new DateTime(1800, 1, 1)).TotalDays;

    private static (int Year, int Month)[] Months(int year, int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(m => (year, m)).ToArray();

    private const string SmallTable = "Land-Ocean: Global Means\nYear,Jan,Feb,Mar,Apr,May,Jun,Jul,Aug,Sep,Oct,Nov,Dec,J-D,D-N,DJF,MAM,JJA,SON\n" +
        "2000,1,1,1,1,1,1,1,1,1,1,1,1,0.50,***,***,1,1,1\n" +
        "2001,.10,.20,.30,.40,.50,.60,.70,.80,.90,1.0,1.1,1.2,0.65,***,***,1,1,1\n";

    /// <summary>Raw value (hundredths of a degree) at month index <paramref name="t"/>, row, column; <c>short.MaxValue</c> is no data.</summary>
    private delegate short Cell(int t, int row, int col);

    private static short Constant(int t, int r, int c) => 100;

    /// <summary>A NetCDF classic file laid out like NASA's, with the months asked for, and one fault if asked.</summary>
    private static byte[] Build((int Year, int Month)[] months, Cell? cell = null, int lats = 90, int lons = 180, float scale = 0.01f,
        bool record = false, string[]? leave = null, int version = 1, short fill = short.MaxValue, int bigText = 0, int bigType = 2)
    {
        cell ??= Constant;
        leave ??= [];
        var n = months.Length;
        var o = new MemoryStream();
        void I(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); o.Write(b); }
        void F(float v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteSingleBigEndian(b, v); o.Write(b); }
        void Pad() { while (o.Length % 4 != 0) o.WriteByte(0); }
        void Name(string s) { I((uint)s.Length); o.Write(Encoding.ASCII.GetBytes(s)); Pad(); }
        void Text(string key, string value) { Name(key); I(2); I((uint)value.Length); o.Write(Encoding.ASCII.GetBytes(value)); Pad(); }
        void Float(string key, float value) { Name(key); I(5); I(1); F(value); }
        void Short(string key, short value) { Name(key); I(3); I(1); o.WriteByte((byte)(value >> 8)); o.WriteByte((byte)value); o.WriteByte(0); o.WriteByte(0); }

        var data = new List<(string Name, byte[] Bytes)>();
        data.Add(("lat", Floats(Enumerable.Range(0, lats).Select(i => -89f + 2 * i))));
        data.Add(("lon", Floats(Enumerable.Range(0, lons).Select(i => -179f + 2 * i))));
        data.Add(("time", Ints(months.Select(m => Days(m.Year, m.Month)))));
        var values = new byte[(long)n * lats * lons * 2];
        for (var t = 0; t < n; t++)
            for (var r = 0; r < lats; r++)
                for (var c = 0; c < lons; c++)
                    BinaryPrimitives.WriteInt16BigEndian(values.AsSpan((int)(((long)t * lats + r) * lons + c) * 2, 2), r < 90 && c < 180 ? cell(t, r, c) : (short)100);
        data.Add(("tempanomaly", values));
        data = data.Where(d => !leave.Contains(d.Name)).ToList();

        long[] begins = new long[data.Count];
        for (var pass = 0; pass < 2; pass++)
        {
            o.SetLength(0);
            o.Write("CDF"u8); o.WriteByte((byte)version);
            I(record ? (uint)n : 0);
            I(10); I(4);
            Name("lat"); I((uint)lats);
            Name("lon"); I((uint)lons);
            Name("time"); I(record ? 0u : (uint)n);
            Name("nv"); I(2);
            I(12); I(bigText > 0 ? 2u : 1u); Text("title", "GISTEMP Surface Temperature Analysis");
            if (bigText > 0) { Name("history"); I((uint)bigType); I((uint)bigText); o.Write(new byte[bigText * (bigType == 3 ? 2 : bigType == 6 ? 8 : 1)]); Pad(); }
            I(11); I((uint)data.Count);
            for (var k = 0; k < data.Count; k++)
            {
                var name = data[k].Name;
                Name(name);
                var dims = name switch { "lat" => new[] { 0 }, "lon" => new[] { 1 }, "time" => new[] { 2 }, _ => new[] { 2, 0, 1 } };
                I((uint)dims.Length);
                foreach (var d in dims) I((uint)d);
                if (name == "tempanomaly")
                {
                    I(12); I(3);
                    Text("units", "K");
                    Float("scale_factor", scale);
                    Short("_FillValue", fill);
                }
                else if (name == "time") { I(12); I(1); Text("units", "days since 1800-01-01 00:00:00"); }
                else { I(0); I(0); } // no attributes: the absent list is a zero tag and a zero count
                I(name == "time" || name == "tempanomaly" ? (name == "time" ? 4u : 3u) : 5u);
                I((uint)data[k].Bytes.Length);
                if (version == 2) { I((uint)(begins[k] >> 32)); I((uint)begins[k]); } else I((uint)begins[k]);
            }
            var at = o.Length;
            for (var k = 0; k < data.Count; k++) { begins[k] = at; at += (data[k].Bytes.Length + 3) & ~3; }
        }
        foreach (var d in data) { o.Write(d.Bytes); Pad(); }
        return o.ToArray();

        static byte[] Floats(IEnumerable<float> v) { var m = new MemoryStream(); foreach (var f in v) { var b = new byte[4]; BinaryPrimitives.WriteSingleBigEndian(b, f); m.Write(b); } return m.ToArray(); }
        static byte[] Ints(IEnumerable<int> v) { var m = new MemoryStream(); foreach (var f in v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, f); m.Write(b); } return m.ToArray(); }
    }

    private static IReadOnlyList<ClimateYear> Read(byte[] file, string table = SmallTable) => Gistemp.Read(file, table);

    [Fact]
    public void TheSmallFileIsReadBackExactly()
    {
        // The builder itself: one full year, one value per month, every square the same.
        var y = Read(Build(Months(2000, 1, 12), (t, r, c) => (short)(100 + t))).Single();
        Assert.Equal(2000, y.Year);
        Assert.Equal(1.055, y.Map.Nearest(-89, -179), 6); // mean of 100..111 hundredths
        Assert.Equal(0.5, y.GlobalMeanC);
    }

    [Fact]
    public void TheNineMonthRuleKeepsNineAndDropsEight()
    {
        // Row 0: column 0 has months 1-9, column 1 months 1-8, column 2 all 12; every other square has none.
        short Cell(int t, int r, int c) => r == 0 && (c == 2 || (c == 0 && t < 9) || (c == 1 && t < 8)) ? (short)(100 + t) : short.MaxValue;
        var map = Read(Build(Months(2000, 1, 12), Cell)).Single().Map;
        Assert.Equal(1.04, map.Nearest(-89, -179), 6);       // mean of 100..108
        Assert.True(double.IsNaN(map.Nearest(-89, -177)));   // 8 months
        Assert.Equal(1.055, map.Nearest(-89, -175), 6);
        Assert.True(double.IsNaN(map.Nearest(-87, -179)));
    }

    [Theory]
    [InlineData(1, 1)]    // January only: one month is enough
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 3)]
    [InlineData(7, 6)]
    [InlineData(9, 7)]
    [InlineData(11, 9)]
    public void APartYearNeedsThreeQuartersOfItsMonthsRoundedUp(int months, int needed)
    {
        // Column 0 has exactly the months needed, column 1 one fewer (when that is still at least one).
        short Cell(int t, int r, int c) => r != 0 ? short.MaxValue : t >= 12 && ((c == 0 && t - 12 < needed) || (c == 1 && t - 12 < needed - 1)) ? (short)200 : short.MaxValue;
        var months2 = Months(2000, 1, 12).Concat(Months(2001, 1, months)).ToArray();
        var years = Read(Build(months2, Cell));
        var part = years.Single(y => y.Year == 2001);
        Assert.True(part.IsPartial);
        Assert.Equal(months, part.Months);
        Assert.Equal(2.0, part.Map.Nearest(-89, -179), 6);
        if (needed > 1) Assert.True(double.IsNaN(part.Map.Nearest(-89, -177)), "one month short");
        Assert.True(double.IsNaN(part.Map.Nearest(-89, -175)));
    }

    [Fact]
    public void LabelsFollowTheMonthsOfTheLastYear()
    {
        var years = Read(Build(Months(2000, 1, 12).Concat(Months(2027, 1, 1)).ToArray()));
        Assert.Equal("2027 so far (Jan)", years[1].Label);
        Assert.Equal("2000", years[0].Label);
        Assert.Equal(1, years[1].LastMonth);
        years = Read(Build(Months(2000, 1, 12).Concat(Months(2027, 1, 2)).ToArray()));
        Assert.Equal("2027 so far (Jan–Feb)", years[1].Label);
        years = Read(Build(Months(2000, 1, 12).Concat(Months(2027, 1, 12)).ToArray()));
        Assert.Equal("2027", years[1].Label);
        Assert.False(years[1].IsPartial);
    }

    [Fact]
    public void AYearMissingFromTheTableHasNoGlobalMean()
    {
        var years = Read(Build(Months(2000, 1, 12).Concat(Months(2005, 1, 12)).Concat(Months(2006, 1, 3)).ToArray()));
        Assert.Equal(0.5, years[0].GlobalMeanC);
        Assert.Null(years[1].GlobalMeanC);
        Assert.Null(years[2].GlobalMeanC);
        // The part year needs every one of its months in the table.
        Assert.Equal(0.20, Read(Build(Months(2000, 1, 12).Concat(Months(2001, 1, 3)).ToArray()))[1].GlobalMeanC!.Value, 6);
        var noMarch = SmallTable.Replace("2001,.10,.20,.30", "2001,.10,.20,***");
        Assert.Null(Read(Build(Months(2000, 1, 12).Concat(Months(2001, 1, 3)).ToArray()), noMarch)[1].GlobalMeanC);
    }

    [Fact]
    public void AFullYearWithoutAYearTotalInTheTableHasNoGlobalMean()
    {
        var missing = SmallTable.Replace("0.50,***", "***,***");
        Assert.Null(Read(Build(Months(2000, 1, 12)), missing).Single().GlobalMeanC);
    }

    [Fact]
    public void ReadsVersion2Files() =>
        Assert.Equal(2000, Read(Build(Months(2000, 1, 12), version: 2)).Single().Year);

    // ---- Refusals ----

    /// <summary>The refusal must come from one of the reader's own checks, not from the catch-all around it.</summary>
    private static void AssertRefusedByAGuard(byte[] file, string why, string table = SmallTable, string? messagePart = null)
    {
        var ex = Record.Exception(() => Gistemp.Read(file, table));
        var fe = Assert.IsType<FormatException>(ex);
        Assert.True(fe.InnerException is null, $"{why}: caught by the catch-all ({fe.InnerException?.GetType().Name}), not by a check");
        if (messagePart != null) Assert.Contains(messagePart, fe.Message);
    }

    [Fact]
    public void RefusesARecordTimeDimension() =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), record: true), "record dimension", messagePart: "record");

    [Fact]
    public void RefusesAnotherScaleFactor() =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), scale: 0.001f), "scale 0.001", messagePart: "scale");

    [Fact]
    public void RefusesAnotherFillValue() =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), fill: -32768), "fill -32768", messagePart: "fill");

    [Theory, InlineData("lat"), InlineData("lon"), InlineData("time"), InlineData("tempanomaly")]
    public void RefusesAMissingVariable(string name) =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), leave: [name]), $"no {name}", messagePart: name);

    [Theory, InlineData(89, 180), InlineData(90, 179), InlineData(91, 180), InlineData(45, 360)]
    public void RefusesAShapeOtherThan90By180(int lats, int lons) =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), lats: lats, lons: lons), $"{lats} x {lons}", messagePart: "90");

    [Fact]
    public void RefusesAValueNoPlaceOnEarthHas() =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), (t, r, c) => t == 3 && r == 40 && c == 40 ? (short)20000 : (short)100), "200 degrees", messagePart: "outside");

    public static TheoryData<string, (int, int)[]> BadMonths => new()
    {
        { "a month missing from the middle", Months(2000, 1, 3).Concat(Months(2000, 5, 12)).ToArray() },
        { "a repeated month", Months(2000, 1, 6).Concat(Months(2000, 6, 12)).ToArray() },
        { "months out of order", Months(2000, 2, 2).Concat(Months(2000, 1, 1)).Concat(Months(2000, 3, 12)).ToArray() },
        { "years out of order", Months(2001, 1, 12).Concat(Months(2000, 1, 12)).ToArray() },
        { "a year that does not begin in January", Months(2000, 2, 12) },
        { "a year before the last with fewer than 12 months", Months(2000, 1, 6).Concat(Months(2001, 1, 12)).ToArray() },
        { "a last year with a gap", Months(2000, 1, 12).Concat(Months(2001, 1, 2)).Concat(Months(2001, 4, 5)).ToArray() },
    };

    [Theory, MemberData(nameof(BadMonths))]
    public void RefusesMonthsNasaDoesNotPublish(string what, (int, int)[] months) =>
        AssertRefusedByAGuard(Build(months), what, messagePart: "month");

    [Fact]
    public void RefusesNoMonthsAtAll() =>
        AssertRefusedByAGuard(Build([]), "no months");

    [Fact]
    public void RefusesAFileCutShort()
    {
        var file = Unpack(Packed());
        for (var i = 0; i < 100; i++)
        {
            var part = file.AsSpan(0, (int)((long)file.Length * i / 100)).ToArray();
            AssertRefusedByAGuard(part, $"cut at {part.Length}", Table());
        }
        AssertRefusedByAGuard(file.AsSpan(0, file.Length - 1).ToArray(), "last byte missing", Table());
        // The header is the first few kilobytes; every cut inside it is refused too.
        for (var cut = 0; cut < 1500; cut += 7) AssertRefusedByAGuard(file.AsSpan(0, cut).ToArray(), $"header cut at {cut}", Table());
    }

    [Fact]
    public void RefusesAGzipCutShort()
    {
        var gz = Packed();
        for (var i = 0; i < 100; i++)
            AssertRefusedByAGuard(gz.AsSpan(0, (int)((long)gz.Length * i / 100)).ToArray(), $"gzip cut at {i}%", Table());
        AssertRefusedByAGuard(gz.AsSpan(0, gz.Length - 1).ToArray(), "gzip without its last byte", Table());
    }

    [Fact]
    public void AcceptsBytesAfterTheEndOfTheData()
    {
        var file = Build(Months(2000, 1, 12));
        var longer = file.Concat(new byte[8]).ToArray();
        // Extra bytes after the last variable are harmless to NetCDF (a cut file is the fault, and is refused above).
        Assert.Single(Read(longer));
    }

    [Fact]
    public void RefusesAGzipThatSaysItsSizeWrongly()
    {
        var gz = Packed();
        var wrong = (byte[])gz.Clone();
        wrong[^4]++;
        AssertRefusedByAGuard(wrong, "size one byte more", Table());
        wrong = (byte[])gz.Clone();
        wrong[^1] = 0xFF;   // about 4 GB
        AssertRefusedByAGuard(wrong, "size 4 GB", Table());
    }

    private static byte[] Gzip(Func<Stream, long> write, out long written)
    {
        var packed = new MemoryStream();
        using (var gz = new GZipStream(packed, CompressionLevel.Optimal, true)) written = write(gz);
        return packed.ToArray();
    }

    [Fact]
    public void ACutGzipThatAnnouncesAHugeSizeAllocatesLittle()
    {
        // A cut file has bytes of the data where the trailer should be: here they say 250 million.
        var cut = Packed().AsSpan(0, 100_000).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(cut.AsSpan(cut.Length - 4, 4), 250_000_000);
        var before = GC.GetAllocatedBytesForCurrentThread();
        AssertRefusedByAGuard(cut, "cut gzip announcing 250 MB", Table());
        var used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(used < 20_000_000, $"{used:N0} bytes allocated for a cut gzip");
    }

    [Fact]
    public void AGzipThatUnpacksBeyondTheLimitIsRefusedWithoutKeepingIt()
    {
        // 150 MB of zeros is about 150 KB packed. Announced truthfully, or with a small size.
        var zeros = Gzip(s => { var chunk = new byte[1 << 20]; for (var i = 0; i < 150; i++) s.Write(chunk); return 150L << 20; }, out _);
        Assert.True(zeros.Length < 1_000_000);
        var before = GC.GetAllocatedBytesForCurrentThread();
        AssertRefusedByAGuard(zeros, "150 MB announced", Table());
        var lie = (byte[])zeros.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(lie.AsSpan(lie.Length - 4, 4), 1000);
        AssertRefusedByAGuard(lie, "150 MB announced as 1000 bytes", Table());
        var used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(used < 20_000_000, $"{used:N0} bytes allocated for a gzip over the limit");
    }

    [Theory, InlineData(2), InlineData(1), InlineData(3), InlineData(6)]
    public void RefusesAnAttributeOver64Kilobytes(int type)
    {
        var size = type switch { 3 => 2, 6 => 8, _ => 1 };
        var before = GC.GetAllocatedBytesForCurrentThread();
        AssertRefusedByAGuard(Build(Months(2000, 1, 12), bigText: 65536 / size + 1, bigType: type), $"type {type} attribute over 64 KB", messagePart: "64 KB");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 20_000_000);
        // Just under the limit is fine.
        Assert.Single(Read(Build(Months(2000, 1, 12), bigText: 65536 / size, bigType: type)));
    }

    [Fact]
    public void RefusesNonsense()
    {
        Assert.Throws<FormatException>(() => Gistemp.Read([], Table()));
        Assert.Throws<FormatException>(() => Gistemp.Read(new byte[2000], Table()));
        Assert.Throws<FormatException>(() => Gistemp.Read(Encoding.ASCII.GetBytes("CDF\u0001not really"), Table()));
        Assert.Throws<FormatException>(() => Gistemp.Read([0x1F, 0x8B, 8, 0, 0, 0, 0, 0], Table()));
        Assert.Throws<FormatException>(() => Gistemp.Read(Build(Months(2000, 1, 12)).Select(b => (byte)(b ^ 0x5A)).ToArray(), SmallTable));
        Assert.Throws<ArgumentNullException>(() => Gistemp.Read(null!, Table()));
        Assert.Throws<ArgumentNullException>(() => Gistemp.Read(Packed(), null!));
    }

    [Fact]
    public void DamagedHeaderBytesGiveAYearListOrACheckedRefusalOnly()
    {
        var good = Build(Months(2000, 1, 12));
        var headerEnd = (int)NetCdfClassic.Read(good).Variables.Values.Min(v => v.Begin);
        var refused = 0;
        for (var at = 0; at < headerEnd; at++)
            foreach (var v in new byte[] { 0, 1, 0x7F, 0x80, 0xFF })
            {
                var g = (byte[])good.Clone();
                g[at] = v;
                var before = GC.GetAllocatedBytesForCurrentThread();
                var ex = Record.Exception(() => Gistemp.Read(g, SmallTable));
                Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 40_000_000, $"octet {at} = {v}: too much memory");
                if (ex == null) continue;
                refused++;
                var fe = Assert.IsType<FormatException>(ex);
                Assert.True(fe.InnerException is null, $"octet {at} = {v}: caught by the catch-all ({fe.InnerException?.GetType().Name})");
            }
        Assert.True(refused > 100);
    }

    // ---- The table ----

    [Theory]
    [InlineData("")]
    [InlineData("Land-Ocean: Global Means\n")]
    [InlineData("Year,Jan,Feb\n2000,1,2\n")]
    public void RefusesATableWithoutItsColumns(string table) =>
        AssertRefusedByAGuard(Build(Months(2000, 1, 12)), "table", table);

    [Theory]
    [InlineData("2000,1,1,1,1,1,1,1,1,1,1,1,1,abc,***,***,1,1,1")]
    [InlineData("2000,1,1,1,1,1,1,1,1,1,1,1,1,0.50")]
    [InlineData("twenty,1,1,1,1,1,1,1,1,1,1,1,1,0.50,***,***,1,1,1")]
    [InlineData("2000,1,1,1,1,1,1,1,1,1,1,1,1,0.50,***,***,1,1,1\n2000,1,1,1,1,1,1,1,1,1,1,1,1,0.50,***,***,1,1,1")]
    [InlineData("2000,1,1,1,1,1,1,1,1,1,1,1,1,NaN,***,***,1,1,1")]
    public void RefusesATableRowThatIsNotWhatNasaPublishes(string row)
    {
        var table = "Land-Ocean: Global Means\nYear,Jan,Feb,Mar,Apr,May,Jun,Jul,Aug,Sep,Oct,Nov,Dec,J-D,D-N,DJF,MAM,JJA,SON\n" + row + "\n";
        AssertRefusedByAGuard(Build(Months(2000, 1, 12)), "row", table);
    }

    [Fact]
    public void TheRealTableWritesStarsForAMonthNotYetKnown()
    {
        // 2026 has *** for December and J-D; its global mean comes from the 11 months that are known.
        Assert.Contains("***", Table());
        var years = Real();
        Assert.Equal(-0.17, Year(years, 1880).GlobalMeanC!.Value, 6);
        Assert.Equal(1.19, Year(years, 2025).GlobalMeanC!.Value, 6);
    }

    // ---- The whole real file ----

    /// <summary>The whole real file (gzipped), if the variable EW3D_GISTEMP_FULL names one.</summary>
    private static string? RealFile()
    {
        var path = Environment.GetEnvironmentVariable("EW3D_GISTEMP_FULL");
        return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
    }

    [Fact]
    [Trait("Category", "Perf")]
    public void ReadsTheWholeRealFileQuickly()
    {
        var path = RealFile();
        if (path == null)
        {
            output.WriteLine("skipped: EW3D_GISTEMP_FULL is not set");
            return;
        }
        var gz = File.ReadAllBytes(path);
        var table = Table();
        Gistemp.Read(gz, table); // warm up
        GC.Collect();
        var allocated = GC.GetTotalAllocatedBytes(true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var years = Gistemp.Read(gz, table);
        sw.Stop();
        allocated = GC.GetTotalAllocatedBytes(true) - allocated;
        output.WriteLine($"{years.Count} years in {sw.ElapsedMilliseconds} ms, {allocated / 1_000_000.0:F1} MB allocated");
        Assert.Equal(147, years.Count);
        Assert.Equal(1880, years[0].Year);
        Assert.Equal(2026, years[^1].Year);
        Assert.True(sw.Elapsed.TotalSeconds < 2, $"{sw.ElapsedMilliseconds} ms");
        Assert.True(allocated < 57_144_536 + 20_000_000, $"{allocated:N0} bytes allocated");
    }
}
