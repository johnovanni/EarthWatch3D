using System.Globalization;
using AstroCore.Earth;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>A volcano in the Smithsonian Holocene list.</summary>
public sealed record KnownVolcano(int Vnum, string Name, string Country, GeoPosition Position);

/// <summary>The Smithsonian Holocene volcano list bundled with the app (names and positions by volcano number).</summary>
public sealed class VolcanoList
{
    private const string Resource = "EarthWatch3D.Core.Volcanoes.holocene-volcanoes.csv";
    private readonly Dictionary<int, KnownVolcano> _byNumber;

    private VolcanoList(Dictionary<int, KnownVolcano> byNumber, string citation)
    {
        _byNumber = byNumber;
        Citation = citation;
    }

    public static VolcanoList Bundled { get; } = LoadBundled();

    public int Count => _byNumber.Count;

    /// <summary>How to cite the database, as the first header line of the file.</summary>
    public string Citation { get; }

    public KnownVolcano? Find(int vnum) => _byNumber.GetValueOrDefault(vnum);

    private static VolcanoList LoadBundled()
    {
        using var s = typeof(VolcanoList).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException("The bundled volcano list is missing");
        using var reader = new StreamReader(s, System.Text.Encoding.UTF8);
        return Parse(reader);
    }

    private static VolcanoList Parse(TextReader reader)
    {
        var byNumber = new Dictionary<int, KnownVolcano>();
        var citation = "";
        string? line;
        var sawHeader = false;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                if (citation.Length == 0) citation = line[2..];
                continue;
            }
            if (line.Length == 0) continue;
            if (!sawHeader) { sawHeader = true; continue; } // vnum,name,country,lat,lon
            var f = SplitCsv(line);
            if (f.Count == 5
                && int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var vnum)
                && double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
                && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)
                byNumber[vnum] = new KnownVolcano(vnum, f[1], f[2], new GeoPosition(lat, lon));
        }
        return new VolcanoList(byNumber, citation);
    }

    /// <summary>Splits one CSV line; a field in double quotes may hold commas, "" is a quote.</summary>
    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var sb = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }
}
