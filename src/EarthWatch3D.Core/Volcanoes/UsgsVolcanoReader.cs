using System.Globalization;
using System.Text.Json;
using GlobeCore.Logging;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>One USGS volcano notice that raised the alert level above normal.</summary>
public sealed record UsgsAlert(int Vnum, string Name, string AlertLevel, string ColorCode, DateTime NoticeSentUtc, Uri? NoticeUrl);

/// <summary>Reads the USGS "elevated volcanoes" list. Bad entries are logged and skipped.</summary>
public static class UsgsVolcanoReader
{
    /// <summary>The alerts; an empty array means none are above normal. Throws <see cref="FormatException"/>
    /// when the JSON is not an array (a changed format is a failed check).</summary>
    public static IReadOnlyList<UsgsAlert> Read(Stream s, IAppLog log)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(s); }
        catch (JsonException e) { throw new FormatException("USGS volcano list is not JSON", e); }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                throw new FormatException("USGS volcano list is not an array");
            var result = new List<UsgsAlert>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) { log.Warn("USGS volcanoes: entry is not an object; skipped"); continue; }
                var name = Str(e, "volcano_name") ?? "";
                if (!int.TryParse(Str(e, "vnum"), NumberStyles.None, CultureInfo.InvariantCulture, out var vnum))
                { log.Warn($"USGS volcanoes: no volcano number for '{name}'; skipped"); continue; }
                if (!DateTime.TryParseExact(Str(e, "sent_utc"), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var sent))
                { log.Warn($"USGS volcanoes: unreadable notice time for '{name}'; skipped"); continue; }
                var url = Uri.TryCreate(Str(e, "notice_url"), UriKind.Absolute, out var u) ? u : null;
                result.Add(new UsgsAlert(vnum, name, Str(e, "alert_level") ?? "", Str(e, "color_code") ?? "", sent, url));
            }
            return result;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
