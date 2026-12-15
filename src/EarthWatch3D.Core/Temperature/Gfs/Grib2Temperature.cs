using System.Buffers.Binary;

namespace EarthWatch3D.Core.Temperature.Gfs;

/// <summary>One decoded hour of NOAA GFS 2 m air temperature.</summary>
/// <param name="ValidUtc">The hour the map is for (run time plus forecast hours).</param>
/// <param name="RunUtc">When the model run started.</param>
/// <param name="Grid">1440 x 721 values in °C, row 0 at 90°N, column 0 at 0°E, 0.25° apart.</param>
public sealed record TemperatureMap(DateTime ValidUtc, DateTime RunUtc, ScalarGrid Grid);

/// <summary>
/// Reads one GRIB2 message of GFS "TMP:2 m above ground" (0.25° global grid, data template 5.3: complex packing
/// with spatial differencing) in plain C#. Only that exact layout is accepted; anything else, and any message that
/// is damaged or cut short, is a <see cref="FormatException"/> and nothing else. So is a map with a temperature no place
/// on Earth has: damage inside the packed values cannot be seen in any other way. Octet numbers below are 1-based within
/// their section, as in the WMO tables. Checked against ECMWF eccodes: the same to 1e-13 °C before a value is stored as a
/// float, which rounds it by up to 0.000004 °C.
/// </summary>
public static class Grib2Temperature
{
    private const int Width = 1440, Height = 721, Points = Width * Height;
    private const int MaxForecastHours = 10000;
    /// <summary>Generous limits in °C: the records measured are -89.2 and 56.7.</summary>
    private const double Coldest = -110, Warmest = 75;

    /// <exception cref="FormatException">The bytes are not exactly one GFS 2 m temperature message.</exception>
    public static TemperatureMap Read(byte[] message)
    {
        ArgumentNullException.ThrowIfNull(message);
        try
        {
            return Decode(message);
        }
        // Every length is checked before use, so these are not expected; they only keep the promise that
        // damaged bytes never surface as anything but FormatException.
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException or InvalidOperationException)
        {
            throw new FormatException("The GRIB2 message is damaged.", ex);
        }
    }

    private static TemperatureMap Decode(byte[] g)
    {
        // Section 0: "GRIB", reserved, discipline 0, edition 2, total length (8 octets).
        if (g.Length < 16 || g[0] != 'G' || g[1] != 'R' || g[2] != 'I' || g[3] != 'B') throw Bad("It is not a GRIB message.");
        if (g[6] != 0) throw Bad("The discipline is not meteorological (0).");
        if (g[7] != 2) throw Bad("It is not GRIB edition 2.");
        if (BinaryPrimitives.ReadUInt64BigEndian(g.AsSpan(8, 8)) != (ulong)g.Length) throw Bad("The message length does not match its data.");

        // Sections 1, 3, 4, 5, 6, 7 in that order, then "7777". Section 2 (local use) is allowed after 1.
        var s1 = Section(g, 16, 1, 21, out var p);
        if (p + 5 <= g.Length && g[p + 4] == 2) Section(g, p, 2, 5, out p);
        var s3 = Section(g, p, 3, 72, out p);
        var s4 = Section(g, p, 4, 34, out p);
        var s5 = Section(g, p, 5, 49, out p);
        var s6 = Section(g, p, 6, 6, out p);
        var s7 = Section(g, p, 7, 5, out p);
        if (p + 4 != g.Length || g[p] != '7' || g[p + 1] != '7' || g[p + 2] != '7' || g[p + 3] != '7') throw Bad("The message does not end with 7777.");

        var run = ReferenceTime(g, s1);
        CheckGrid(g, s3);
        var forecastHours = CheckProduct(g, s4);
        if (U(g, s6 + 5, 1) != 255) throw Bad("The message has a bitmap (octet 6 of section 6 is not 255).");

        DateTime valid;
        try { valid = run.AddHours(forecastHours); }
        catch (ArgumentOutOfRangeException) { throw Bad("The forecast time is out of range."); }

        var values = DecodeData(g, s5, s7);
        return new TemperatureMap(valid, run, new ScalarGrid(Width, Height, 90, -0.25, 0, 0.25, values));
    }

    /// <summary>Checks section <paramref name="number"/> starts at <paramref name="at"/> and fits; returns its start and the start of the next.</summary>
    private static int Section(byte[] g, int at, int number, int minLength, out int next)
    {
        if (at < 0 || at > g.Length - 5) throw Bad($"Section {number} is missing.");
        long length = BinaryPrimitives.ReadUInt32BigEndian(g.AsSpan(at, 4));
        if (g[at + 4] != number) throw Bad($"Expected section {number}.");
        if (length < minLength || at + length > g.Length - 4) throw Bad($"Section {number} has a wrong length.");
        next = (int)(at + length);
        return at;
    }

    private static DateTime ReferenceTime(byte[] g, int s1)
    {
        try
        {
            return new DateTime((int)U(g, s1 + 12, 2), (int)U(g, s1 + 14, 1), (int)U(g, s1 + 15, 1), (int)U(g, s1 + 16, 1), (int)U(g, s1 + 17, 1), (int)U(g, s1 + 18, 1), DateTimeKind.Utc);
        }
        catch (ArgumentOutOfRangeException) { throw Bad("The run time is not a valid date."); }
    }

    private static void CheckGrid(byte[] g, int s3)
    {
        if (U(g, s3 + 6, 4) != Points) throw Bad("The grid does not have 1,038,240 points.");
        if (U(g, s3 + 10, 1) != 0) throw Bad("The grid has a list of point counts (reduced grid).");
        if (U(g, s3 + 12, 2) != 0) throw Bad("The grid is not template 3.0 (latitude/longitude).");
        if (U(g, s3 + 30, 4) != Width || U(g, s3 + 34, 4) != Height) throw Bad("The grid is not 1440 x 721.");
        if (U(g, s3 + 38, 4) != 0 || U(g, s3 + 42, 4) is not (0 or 0xFFFFFFFF)) throw Bad("The grid has an angle unit other than millionths of a degree.");
        // Latitude/longitude in millionths of a degree (sign-magnitude): 90°N 0°E to 90°S 359.75°E, 0.25° steps.
        if (Signed(g, s3 + 46, 4) != 90_000_000 || Signed(g, s3 + 50, 4) != 0) throw Bad("The grid does not start at 90°N, 0°E.");
        if (Signed(g, s3 + 55, 4) != -90_000_000 || Signed(g, s3 + 59, 4) != 359_750_000) throw Bad("The grid does not end at 90°S, 359.75°E.");
        if (U(g, s3 + 63, 4) != 250_000 || U(g, s3 + 67, 4) != 250_000) throw Bad("The grid is not 0.25° apart.");
        if (U(g, s3 + 71, 1) != 0) throw Bad("The scan mode is not 0 (west to east, north to south).");
    }

    /// <summary>Checks the product is 2 m air temperature and returns the forecast hours.</summary>
    private static long CheckProduct(byte[] g, int s4)
    {
        if (U(g, s4 + 5, 2) != 0) throw Bad("The product has coordinate values.");
        if (U(g, s4 + 7, 2) != 0) throw Bad("The product is not template 4.0.");
        if (U(g, s4 + 9, 1) != 0 || U(g, s4 + 10, 1) != 0) throw Bad("The parameter is not temperature (0/0).");
        if (U(g, s4 + 17, 1) != 1) throw Bad("The forecast time is not in hours.");
        var hours = U(g, s4 + 18, 4);
        if (hours > MaxForecastHours) throw Bad("The forecast time is out of range.");
        if (U(g, s4 + 22, 1) != 103 || U(g, s4 + 23, 1) != 0 || U(g, s4 + 24, 4) != 2) throw Bad("The level is not 2 m above ground.");
        return hours;
    }

    private static float[] DecodeData(byte[] g, int s5, int s7)
    {
        if (U(g, s5 + 5, 4) != Points) throw Bad("The data does not have 1,038,240 points.");
        if (U(g, s5 + 9, 2) != 3) throw Bad("The data is not template 5.3 (complex packing, spatial differencing).");
        var reference = BinaryPrimitives.ReadSingleBigEndian(g.AsSpan(s5 + 11, 4));
        var binaryScale = (int)Signed(g, s5 + 15, 2);
        var decimalScale = (int)Signed(g, s5 + 17, 2);
        var referenceBits = (int)U(g, s5 + 19, 1);
        if (U(g, s5 + 22, 1) != 0) throw Bad("The data uses missing values (octet 23 of section 5 is not 0).");
        var groups = U(g, s5 + 31, 4);
        var widthReference = (int)U(g, s5 + 35, 1);
        var widthBits = (int)U(g, s5 + 36, 1);
        var lengthReference = U(g, s5 + 37, 4);
        var lengthIncrement = U(g, s5 + 41, 1);
        var lastLength = U(g, s5 + 42, 4);
        var lengthBits = (int)U(g, s5 + 46, 1);
        var order = (int)U(g, s5 + 47, 1);
        var extraOctets = (int)U(g, s5 + 48, 1);

        if (!float.IsFinite(reference) || Math.Abs(binaryScale) > 60 || Math.Abs(decimalScale) > 30) throw Bad("The data scaling is out of range.");
        if (referenceBits > 32 || widthBits > 32 || lengthBits > 32 || widthReference > 32) throw Bad("A packing bit width is out of range.");
        if (order is < 1 or > 2) throw Bad("The spatial differencing order is not 1 or 2.");
        if (extraOctets is < 1 or > 4) throw Bad("The extra descriptor size is out of range.");
        if (groups < 1 || groups > Points) throw Bad("The number of groups is out of range.");

        var n = (int)groups;
        var data = g.AsSpan(s7 + 5, (int)BinaryPrimitives.ReadUInt32BigEndian(g.AsSpan(s7, 4)) - 5);

        // Extra descriptors: the first "order" values (unsigned), then the overall minimum (signed).
        var extraBytes = (order + 1) * extraOctets;
        if (data.Length < extraBytes) throw Bad("The data section is too short.");
        var first = new long[order];
        for (var i = 0; i < order; i++) first[i] = (long)Unsigned(data.Slice(i * extraOctets, extraOctets));
        var minimum = SignedMagnitude(data.Slice(order * extraOctets, extraOctets));
        var reader = new BitReader(data[extraBytes..]);

        // Group tables, each padded to a whole byte.
        var refs = new uint[n];
        var widths = new byte[n];
        var lengths = new int[n];
        reader.Require((long)n * referenceBits);
        for (var i = 0; i < n; i++) refs[i] = (uint)reader.Read(referenceBits);
        reader.Align();
        reader.Require((long)n * widthBits);
        for (var i = 0; i < n; i++)
        {
            var w = reader.Read(widthBits) + (ulong)widthReference;
            if (w > 32) throw Bad("A group is wider than 32 bits.");
            widths[i] = (byte)w;
        }
        reader.Align();
        reader.Require((long)n * lengthBits);
        long total = 0, bits = 0;
        for (var i = 0; i < n; i++)
        {
            var coded = reader.Read(lengthBits); // the table has N entries; the last one is replaced by octets 43-46
            long len = i == n - 1 ? lastLength : (long)(coded * lengthIncrement + lengthReference);
            if (len > Points) throw Bad("A group is longer than the grid.");
            lengths[i] = (int)len;
            total += len;
            bits += len * widths[i];
        }
        reader.Align();
        if (total != Points) throw Bad("The group lengths do not add up to 1,038,240 points.");
        reader.Require(bits);

        var x = new long[Points];
        var at = 0;
        for (var i = 0; i < n; i++)
        {
            long add = refs[i] + minimum;
            int w = widths[i], end = at + lengths[i];
            if (w == 0) for (; at < end; at++) x[at] = add;
            else for (; at < end; at++) x[at] = (long)reader.Read(w) + add;
        }

        // Undo the spatial differencing; the first "order" values are given as they are.
        if (order == 2)
        {
            x[0] = first[0]; x[1] = first[1];
            for (var i = 2; i < Points; i++) x[i] += 2 * x[i - 1] - x[i - 2];
        }
        else
        {
            x[0] = first[0];
            for (var i = 1; i < Points; i++) x[i] += x[i - 1];
        }

        var scale = Math.Pow(2, binaryScale);
        var divide = Math.Pow(10, decimalScale);
        var values = new float[Points];
        for (var i = 0; i < Points; i++)
        {
            var celsius = (reference + x[i] * scale) / divide - 273.15;
            if (!(celsius >= Coldest && celsius <= Warmest)) throw Bad("A temperature is outside -110 to +75 °C.");   // NaN too
            values[i] = (float)celsius;
        }
        return values;
    }

    // Big-endian helpers. "at" is the 0-based index of the first byte (octet number minus 1, plus the section start).
    private static uint U(byte[] g, int at, int count) => (uint)Unsigned(g.AsSpan(at, count));

    private static long Signed(byte[] g, int at, int count) => SignedMagnitude(g.AsSpan(at, count));

    private static ulong Unsigned(ReadOnlySpan<byte> b)
    {
        ulong v = 0;
        foreach (var x in b) v = (v << 8) | x;
        return v;
    }

    /// <summary>GRIB signed integers: the top bit is the sign, the rest the size (not two's complement).</summary>
    private static long SignedMagnitude(ReadOnlySpan<byte> b)
    {
        var v = Unsigned(b);
        var top = 1UL << (8 * b.Length - 1);
        return (v & top) != 0 ? -(long)(v & (top - 1)) : (long)v;
    }

    private static FormatException Bad(string why) => new("GFS temperature message: " + why);

    /// <summary>Reads up to 32 bits at a time, most significant bit first, through a 64-bit window.</summary>
    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private long _bit;

        public BitReader(ReadOnlySpan<byte> data) { _data = data; _bit = 0; }

        /// <summary>Throws unless <paramref name="count"/> more bits are available.</summary>
        public readonly void Require(long count)
        {
            if (count < 0 || _bit + count > (long)_data.Length * 8) throw Bad("The data section is too short.");
        }

        public void Align() => _bit = (_bit + 7) & ~7L;

        /// <summary>The next <paramref name="width"/> bits (0..32); the caller has checked with <see cref="Require"/>.</summary>
        public ulong Read(int width)
        {
            if (width == 0) return 0;
            var byteAt = (int)(_bit >> 3);
            var shift = (int)(_bit & 7);
            ulong window;
            if (byteAt + 8 <= _data.Length) window = BinaryPrimitives.ReadUInt64BigEndian(_data.Slice(byteAt, 8));
            else
            {
                window = 0;
                for (var i = 0; i < 8; i++) window = (window << 8) | (byteAt + i < _data.Length ? _data[byteAt + i] : (byte)0);
            }
            _bit += width;
            return (window << shift) >> (64 - width);
        }
    }
}
