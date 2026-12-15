using System.Buffers.Binary;
using System.Text;

namespace EarthWatch3D.Core.Temperature.Climate;

/// <summary>The value types of NetCDF classic (codes 1 to 6 in the file).</summary>
internal enum NcType { Byte = 1, Char = 2, Short = 3, Int = 4, Float = 5, Double = 6 }

/// <summary>An attribute: <see cref="Text"/> for characters, <see cref="Numbers"/> for short, int, float and double; a byte attribute keeps neither.</summary>
internal sealed record NcAttribute(string Name, NcType Type, string Text, double[] Numbers);

/// <summary>A variable that has a fixed size: where its values start in the file and how many there are.</summary>
internal sealed record NcVariable(string Name, NcType Type, int[] DimensionIds, long[] Shape, long Count, long Begin,
    IReadOnlyDictionary<string, NcAttribute> Attributes)
{
    /// <summary>Bytes the values take (not counting padding).</summary>
    public long Bytes => Count * NetCdfClassic.SizeOf(Type);
}

/// <summary>The header of a NetCDF classic file: its dimensions, attributes and variables.</summary>
internal sealed record NcFile(int Version, IReadOnlyList<(string Name, long Length)> Dimensions,
    IReadOnlyDictionary<string, NcAttribute> Attributes, IReadOnlyDictionary<string, NcVariable> Variables);

/// <summary>
/// Reads the header of a NetCDF classic file (version 1, or version 2 with 64-bit offsets; big-endian) in plain C#:
/// names, types, shapes and where each variable's values start. Only files without a record (unlimited) dimension
/// are accepted, so every variable is one block of values. Every length is checked before use; anything else is a
/// <see cref="FormatException"/>, and so is a variable whose values do not fit inside the file.
/// </summary>
internal static class NetCdfClassic
{
    private const uint TagDimension = 10, TagVariable = 11, TagAttribute = 12;
    private const int MaxDimensions = 1024;
    private const long MaxAttributeBytes = 64 * 1024;

    internal static int SizeOf(NcType t) => t switch
    {
        NcType.Byte or NcType.Char => 1,
        NcType.Short => 2,
        NcType.Int or NcType.Float => 4,
        _ => 8,
    };

    internal static FormatException Bad(string why) => new(why);

    /// <exception cref="FormatException">The bytes are not a NetCDF classic file of the supported kind.</exception>
    public static NcFile Read(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var h = new Header(file);
        if (file.Length < 8 || file[0] != 'C' || file[1] != 'D' || file[2] != 'F') throw Bad("It is not a NetCDF file.");
        var version = file[3];
        if (version != 1 && version != 2) throw Bad("It is not NetCDF classic version 1 or 2.");
        h.Pos = 4;
        if (h.U32() != 0) throw Bad("The file has records (an unlimited dimension).");

        var dims = new List<(string Name, long Length)>();
        var n = h.ListStart(TagDimension, 8);
        for (var i = 0; i < n; i++)
        {
            var name = h.Name();
            var length = h.U32();
            if (length == 0) throw Bad($"Dimension {name} is a record (unlimited) dimension.");
            dims.Add((name, length));
        }

        var attributes = Attributes(h);

        var variables = new Dictionary<string, NcVariable>();
        n = h.ListStart(TagVariable, 24);
        var found = new List<NcVariable>();
        for (var i = 0; i < n; i++)
        {
            var name = h.Name();
            var rank = h.Count(4);
            if (rank > MaxDimensions) throw Bad($"Variable {name} has too many dimensions.");
            var ids = new int[rank];
            var shape = new long[rank];
            long count = 1;
            for (var d = 0; d < rank; d++)
            {
                var id = h.U32();
                if (id >= dims.Count) throw Bad($"Variable {name} uses a dimension that does not exist.");
                ids[d] = (int)id;
                shape[d] = dims[(int)id].Length;
                if (count > (1L << 40) / shape[d]) throw Bad($"Variable {name} is too large.");
                count *= shape[d];
            }
            var attrs = Attributes(h);
            var type = h.Type();
            var vsize = h.U32();
            var begin = version == 1 ? h.U32() : h.U64();
            if (begin > long.MaxValue) throw Bad($"Variable {name} starts beyond the file.");
            var bytes = count * SizeOf(type);
            if (vsize != uint.MaxValue && vsize < bytes) throw Bad($"Variable {name} has a size smaller than its values.");
            if (!variables.TryAdd(name, new NcVariable(name, type, ids, shape, count, (long)begin, attrs))) throw Bad($"Variable {name} appears twice.");
            found.Add(variables[name]);
        }

        // The values come after the header, and all of them must be in the file (a cut file ends here).
        foreach (var v in found)
        {
            if (v.Begin < h.Pos) throw Bad($"Variable {v.Name} starts inside the header.");
            if (v.Begin > file.Length || v.Bytes > file.Length - v.Begin) throw Bad($"The file ends before the values of {v.Name} do.");
        }
        return new NcFile(version, dims, attributes, variables);
    }

    private static Dictionary<string, NcAttribute> Attributes(Header h)
    {
        var result = new Dictionary<string, NcAttribute>();
        var n = h.ListStart(TagAttribute, 12);
        for (var i = 0; i < n; i++)
        {
            var name = h.Name();
            var type = h.Type();
            var count = h.Count(SizeOf(type));
            var size = SizeOf(type);
            if ((long)count * size > MaxAttributeBytes) throw Bad($"Attribute {name} is larger than 64 KB.");
            var span = h.Take((long)count * size);
            string text = "";
            var numbers = Array.Empty<double>();
            if (type == NcType.Char)
            {
                try { text = Strict.GetString(span).TrimEnd('\0'); }
                catch (DecoderFallbackException) { throw Bad($"Attribute {name} is not text."); }
            }
            else if (type != NcType.Byte)
            {
                numbers = new double[count];
                for (var k = 0; k < count; k++) numbers[k] = Number(type, span.Slice(k * size, size));
            }
            if (!result.TryAdd(name, new NcAttribute(name, type, text, numbers))) throw Bad($"Attribute {name} appears twice.");
        }
        return result;
    }

    private static double Number(NcType type, ReadOnlySpan<byte> b) => type switch
    {
        NcType.Byte => (sbyte)b[0],
        NcType.Short => BinaryPrimitives.ReadInt16BigEndian(b),
        NcType.Int => BinaryPrimitives.ReadInt32BigEndian(b),
        NcType.Float => BinaryPrimitives.ReadSingleBigEndian(b),
        _ => BinaryPrimitives.ReadDoubleBigEndian(b),
    };

    private static readonly UTF8Encoding Strict = new(false, true);

    /// <summary>The values of a float variable, as doubles.</summary>
    public static double[] Floats(byte[] file, NcVariable v)
    {
        if (v.Type != NcType.Float) throw Bad($"Variable {v.Name} is not float.");
        var result = new double[v.Count];
        for (var i = 0; i < result.Length; i++) result[i] = BinaryPrimitives.ReadSingleBigEndian(file.AsSpan((int)(v.Begin + i * 4L), 4));
        return result;
    }

    /// <summary>The values of an int variable.</summary>
    public static int[] Ints(byte[] file, NcVariable v)
    {
        if (v.Type != NcType.Int) throw Bad($"Variable {v.Name} is not int.");
        var result = new int[v.Count];
        for (var i = 0; i < result.Length; i++) result[i] = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan((int)(v.Begin + i * 4L), 4));
        return result;
    }

    /// <summary>Reads the header from the front of the file; every read checks what is left.</summary>
    private sealed class Header(byte[] b)
    {
        public int Pos;

        private void Need(long n)
        {
            if (n < 0 || n > b.Length - Pos) throw Bad("The file ends inside its header.");
        }

        public uint U32()
        {
            Need(4);
            var v = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(Pos, 4));
            Pos += 4;
            return v;
        }

        public ulong U64()
        {
            Need(8);
            var v = BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(Pos, 8));
            Pos += 8;
            return v;
        }

        /// <summary>A count of items that each take at least <paramref name="minBytes"/> more bytes: it cannot be larger than what is left.</summary>
        public int Count(int minBytes)
        {
            var n = U32();
            if (n > (uint)(b.Length - Pos) / (uint)minBytes) throw Bad("A count in the header is larger than the file.");
            return (int)n;
        }

        /// <summary>Reads the tag and count that start a list; an absent list is two zeros.</summary>
        public int ListStart(uint tag, int minItemBytes)
        {
            var t = U32();
            if (t == 0)
            {
                if (U32() != 0) throw Bad("An absent list has a count.");
                return 0;
            }
            if (t != tag) throw Bad("The header lists are not in the expected order.");
            return Count(minItemBytes);
        }

        public NcType Type()
        {
            var t = U32();
            if (t < 1 || t > 6) throw Bad("A value type in the header is unknown.");
            return (NcType)t;
        }

        /// <summary>Takes <paramref name="length"/> bytes followed by zero padding up to a multiple of 4.</summary>
        public ReadOnlySpan<byte> Take(long length)
        {
            var padded = (length + 3) & ~3L;
            Need(padded);
            for (var i = length; i < padded; i++)
                if (b[Pos + (int)i] != 0) throw Bad("The padding in the header is not zero.");
            var span = b.AsSpan(Pos, (int)length);
            Pos += (int)padded;
            return span;
        }

        public string Name()
        {
            var length = U32();
            if (length == 0 || length > 256) throw Bad("A name in the header has a wrong length.");
            try { return Strict.GetString(Take(length)); }
            catch (DecoderFallbackException) { throw Bad("A name in the header is not text."); }
        }
    }
}
