using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;

namespace EarthWatch3D.Core.Temperature.Climate;

/// <summary>One year of NASA GISTEMP: how much warmer each 2° square was than its own 1951–1980 average.</summary>
/// <param name="Months">How many months of the year the file has (12 unless this is the file's last year).</param>
/// <param name="LastMonth">The last month the file has for the year, 1 to 12.</param>
/// <param name="IsPartial">The year is not complete yet.</param>
/// <param name="Map">180 x 90 squares of 2°, first center (-89, -179), in °C of difference; NaN = too few months of data.</param>
/// <param name="GlobalMeanC">NASA's own global mean for the year (the table's J-D, or the mean of the months so far); null if the table does not have it.</param>
public sealed record ClimateYear(int Year, int Months, int LastMonth, bool IsPartial, ScalarGrid Map, double? GlobalMeanC)
{
    private static readonly string[] MonthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>"2025", or for a year in progress "2026 so far (Jan–Nov)", "2027 so far (Jan)".</summary>
    public string Label => !IsPartial
        ? Year.ToString(CultureInfo.InvariantCulture)
        : LastMonth == 1
            ? $"{Year} so far (Jan)"
            : $"{Year} so far (Jan–{MonthNames[LastMonth - 1]})";
}

/// <summary>
/// Turns NASA GISTEMP v4 (the monthly NetCDF classic file "gistemp1200_GHCNv4_ERSSTv5.nc", gzipped or not, and the
/// table of global means "GLB.Ts+dSST.csv") into one map per year. A square's value for a year is the mean of its
/// months; it needs at least 9 of 12 (in the year in progress: three quarters of the months so far, rounded up, and
/// never fewer than 1), otherwise it has no value. Only the exact layout NASA publishes is accepted; anything else,
/// and any file that is damaged or cut short, is a <see cref="FormatException"/> and nothing else.
/// </summary>
public static class Gistemp
{
    private const int Width = 180, Height = 90, Cells = Width * Height;
    private const short Fill = short.MaxValue;
    /// <summary>Generous limit on a monthly difference, in hundredths of °C (the record, measured, is 16.2 °C).</summary>
    private const int MaxHundredths = 5000;
    private const double Scale = 0.01;
    private const int MaxUnpackedBytes = 100 * 1000 * 1000, FirstChunk = 4 * 1024 * 1024;
    private const int FullYearMonths = 12, FullYearNeeded = 9;

    /// <param name="file">The NetCDF file, gzipped or already unpacked.</param>
    /// <param name="globalTableCsv">The text of NASA's table of global means.</param>
    /// <exception cref="FormatException">The bytes are not exactly the layout NASA publishes.</exception>
    public static IReadOnlyList<ClimateYear> Read(byte[] file, string globalTableCsv)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(globalTableCsv);
        try
        {
            var table = ReadTable(globalTableCsv);
            return Decode(Unpack(file), table);
        }
        // Every length is checked before use, so these are not expected; they only keep the promise that
        // damaged bytes never surface as anything but FormatException.
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException or InvalidOperationException)
        {
            throw new FormatException("The climate file is damaged.", ex);
        }
    }

    /// <summary>
    /// The same years with their global means read again from NASA's table (for when only the table has changed): the maps are
    /// kept as they are. A year in progress still has no mean if the table lacks one of its months so far.
    /// </summary>
    /// <exception cref="FormatException">The table is not the layout NASA publishes.</exception>
    public static IReadOnlyList<ClimateYear> WithGlobalMeans(IReadOnlyList<ClimateYear> years, string globalTableCsv)
    {
        ArgumentNullException.ThrowIfNull(years);
        ArgumentNullException.ThrowIfNull(globalTableCsv);
        var table = ReadTable(globalTableCsv);
        return years.Select(y => y with { GlobalMeanC = GlobalMean(table, y.Year, y.Months) }).ToList();
    }

    /// <summary>Reads the table and keeps nothing: to know that it can be used before the large map file is downloaded.</summary>
    /// <exception cref="FormatException">The table is not the layout NASA publishes.</exception>
    public static void CheckTable(string globalTableCsv)
    {
        ArgumentNullException.ThrowIfNull(globalTableCsv);
        ReadTable(globalTableCsv);
    }

    /// <summary>
    /// The unpacked bytes. The size at the end of a gzip file is only a claim (a cut file has data bytes there), so it is
    /// believed no further than the limit and the data actually unpacked: the array starts small and is made as large as
    /// the claim only once that much has been unpacked, and the data must then end exactly there. The real file is one
    /// array with no second copy of it kept.
    /// </summary>
    private static byte[] Unpack(byte[] file)
    {
        if (file.Length < 2 || file[0] != 0x1F || file[1] != 0x8B) return file;
        if (file.Length < 18) throw Bad("The gzip data is cut short.");
        var size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(file.Length - 4, 4));
        if (size == 0 || size > MaxUnpackedBytes) throw Bad("The gzip data announces a size outside the limit.");
        var result = new byte[Math.Min((int)size, FirstChunk)];
        var length = 0;
        try
        {
            using var gz = new GZipStream(new MemoryStream(file, false), CompressionMode.Decompress);
            while (true)
            {
                if (length == result.Length)
                {
                    if (result.Length == (int)size)
                    {
                        if (gz.ReadByte() != -1) throw Bad("The gzip data is larger than it announces.");
                        break;
                    }
                    Array.Resize(ref result, (int)size);
                }
                var got = gz.Read(result, length, result.Length - length);
                if (got == 0) break;
                length += got;
            }
        }
        catch (InvalidDataException)
        {
            throw Bad("The gzip data is damaged.");
        }
        if (length != (int)size) throw Bad("The gzip data is not the size it announces.");
        return result;
    }

    private static IReadOnlyList<ClimateYear> Decode(byte[] file, Dictionary<int, double?[]> table)
    {
        var nc = NetCdfClassic.Read(file);
        var lat = Variable(nc, "lat", NcType.Float, 1);
        var lon = Variable(nc, "lon", NcType.Float, 1);
        var time = Variable(nc, "time", NcType.Int, 1);
        var temp = Variable(nc, "tempanomaly", NcType.Short, 3);

        if (nc.Dimensions[time.DimensionIds[0]].Name != "time" || nc.Dimensions[temp.DimensionIds[0]].Name != "time"
            || nc.Dimensions[temp.DimensionIds[1]].Name != "lat" || nc.Dimensions[temp.DimensionIds[2]].Name != "lon"
            || nc.Dimensions[lat.DimensionIds[0]].Name != "lat" || nc.Dimensions[lon.DimensionIds[0]].Name != "lon")
            throw Bad("The variables do not use the dimensions time, lat and lon.");
        if (lat.Count != Height || lon.Count != Width || temp.Shape[1] != Height || temp.Shape[2] != Width)
            throw Bad("The map is not 90 x 180 squares.");
        var months = (int)time.Count;
        if (months == 0 || temp.Shape[0] != months) throw Bad("The file has no months, or its months do not match its maps.");

        var lats = NetCdfClassic.Floats(file, lat);
        var lons = NetCdfClassic.Floats(file, lon);
        for (var i = 0; i < Height; i++) if (Math.Abs(lats[i] - (-89 + 2.0 * i)) > 0.001) throw Bad("The latitudes are not 2° squares from -89°.");
        for (var i = 0; i < Width; i++) if (Math.Abs(lons[i] - (-179 + 2.0 * i)) > 0.001) throw Bad("The longitudes are not 2° squares from -179°.");

        if (!time.Attributes.TryGetValue("units", out var units) || !units.Text.StartsWith("days since 1800-01-01", StringComparison.Ordinal))
            throw Bad("The time is not in days since 1800-01-01.");
        if (!temp.Attributes.TryGetValue("scale_factor", out var scale) || scale.Numbers.Length != 1 || Math.Abs(scale.Numbers[0] - Scale) > 1e-6)
            throw Bad("The scale factor is not 0.01.");
        if (!temp.Attributes.TryGetValue("_FillValue", out var fill) || fill.Type != NcType.Short || fill.Numbers.Length != 1 || fill.Numbers[0] != Fill)
            throw Bad("The fill value is not 32767.");

        // The year and month of every map come from its time, never from its position.
        var days = NetCdfClassic.Ints(file, time);
        var epoch = new DateTime(1800, 1, 1);
        var yearOf = new int[months];
        var monthOf = new int[months];
        for (var t = 0; t < months; t++)
        {
            if (days[t] < 0 || days[t] > 150_000) throw Bad("A time in the file is out of range.");
            var d = epoch.AddDays(days[t]);
            (yearOf[t], monthOf[t]) = (d.Year, d.Month);
            if (t > 0 && yearOf[t] * 12 + monthOf[t] <= yearOf[t - 1] * 12 + monthOf[t - 1]) throw Bad("The months are repeated or out of order.");
        }

        var result = new List<ClimateYear>();
        var sum = new int[Cells];
        var have = new int[Cells];
        for (var first = 0; first < months;)
        {
            var last = first;
            while (last + 1 < months && yearOf[last + 1] == yearOf[first]) last++;
            var count = last - first + 1;
            for (var k = 0; k < count; k++)
                if (monthOf[first + k] != k + 1) throw Bad($"The months of {yearOf[first]} are not January onward without a gap.");
            if (count < FullYearMonths && last + 1 < months) throw Bad($"{yearOf[first]} has fewer than 12 months but is not the last year.");
            result.Add(MakeYear(file, temp, yearOf[first], first, count, table, sum, have));
            first = last + 1;
        }
        return result;
    }

    private static ClimateYear MakeYear(byte[] file, NcVariable temp, int year, int firstMonth, int count, Dictionary<int, double?[]> table,
        int[] sum, int[] have)
    {
        Array.Clear(sum);
        Array.Clear(have);
        for (var m = 0; m < count; m++)
        {
            var at = (int)(temp.Begin + (long)(firstMonth + m) * Cells * 2);
            var slab = file.AsSpan(at, Cells * 2);
            for (var i = 0; i < Cells; i++)
            {
                var v = BinaryPrimitives.ReadInt16BigEndian(slab.Slice(i * 2, 2));
                if (v == Fill) continue;
                if (v < -MaxHundredths || v > MaxHundredths) throw Bad($"A difference of {v / 100.0:F1} °C is outside what the Earth has had.");
                sum[i] += v;
                have[i]++;
            }
        }

        var needed = count == FullYearMonths ? FullYearNeeded : Math.Max(1, (3 * count + 3) / 4);
        var values = new float[Cells];
        for (var i = 0; i < Cells; i++)
            values[i] = have[i] >= needed ? (float)((double)sum[i] / have[i] * Scale) : float.NaN;
        var map = new ScalarGrid(Width, Height, -89, 2, -179, 2, values);
        return new ClimateYear(year, count, count, count < FullYearMonths, map, GlobalMean(table, year, count));
    }

    /// <summary>NASA's own global mean: the year's J-D, or for a year in progress the mean of the months so far. Null if any of it is missing.</summary>
    private static double? GlobalMean(Dictionary<int, double?[]> table, int year, int months)
    {
        if (!table.TryGetValue(year, out var row)) return null;
        if (months == FullYearMonths) return row[12];
        double sum = 0;
        for (var m = 0; m < months; m++)
        {
            if (row[m] is not { } v) return null;
            sum += v;
        }
        return sum / months;
    }

    private static NcVariable Variable(NcFile nc, string name, NcType type, int rank)
    {
        if (!nc.Variables.TryGetValue(name, out var v)) throw Bad($"The file has no variable {name}.");
        if (v.Type != type || v.DimensionIds.Length != rank) throw Bad($"Variable {name} is not the type or shape expected.");
        return v;
    }

    /// <summary>The table of global means: the rows of a year, Jan to Dec at 0 to 11 and J-D at 12; null where NASA writes ***.</summary>
    private static Dictionary<int, double?[]> ReadTable(string csv)
    {
        string[] expected = ["Year", "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec", "J-D"];
        var lines = csv.Split('\n').Select(l => l.Trim()).ToArray();
        var header = Array.FindIndex(lines, l => l.StartsWith("Year,", StringComparison.Ordinal));
        if (header < 0) throw Bad("The table has no column names (Year, Jan ...).");
        var names = lines[header].Split(',');
        if (names.Length < expected.Length || !names.Take(expected.Length).SequenceEqual(expected))
            throw Bad("The table's columns are not Year, Jan to Dec, J-D.");

        var result = new Dictionary<int, double?[]>();
        for (var i = header + 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            var cells = lines[i].Split(',');
            if (cells.Length != names.Length) throw Bad($"Table row {i + 1} does not have {names.Length} columns.");
            if (!int.TryParse(cells[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year < 1000 || year > 9999)
                throw Bad($"Table row {i + 1} does not begin with a year.");
            var row = new double?[13];
            for (var c = 0; c < 13; c++)
            {
                var text = cells[c + 1];
                if (text == "***") continue;
                if (!double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
                    || !double.IsFinite(v) || Math.Abs(v) > 50)
                    throw Bad($"Table row {i + 1} has a value that is not a number.");
                row[c] = v;
            }
            if (!result.TryAdd(year, row)) throw Bad($"The table has {year} twice.");
        }
        return result;
    }

    private static FormatException Bad(string why) => NetCdfClassic.Bad(why);
}
