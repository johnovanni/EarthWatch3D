using System.Globalization;
using System.Text.Json;
using GlobeCore.Logging;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>One USGS volcano notice that raised the alert level above normal.</summary>
public sealed record UsgsAlert(int Vnum, string Name, string AlertLevel, string ColorCode, DateTime NoticeSentUtc, Uri? NoticeUrl);

/// <summary>
/// Reads the USGS "elevated volcanoes" list. Every entry must be read: a list read in part would under-count the alerts, so
/// one unreadable entry makes the whole check fail (the card then says how old the last good check is).
/// </summary>
public static class UsgsVolcanoReader
{
    // "2026-12-11 20:56:26" as sent today, and ISO 8601 forms ("T", fractions, "Z" or an offset). No zone means UTC.
    private static readonly string[] TimeFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
        "yyyy-MM-dd HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
    ];

    /// <summary>The alerts; an empty array means none are above normal. Throws <see cref="FormatException"/> when the JSON
    /// is not an array or any entry cannot be read (a changed format is a failed check, never "none above normal").</summary>
    /// <param name="log">Notes an entry read without its alert level or color code (shown as "level not given").</param>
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
            int index = 0;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"USGS volcano list: entry {index} is not an object");
                var name = Str(e, "volcano_name") ?? "";
                if (Vnum(e) is not { } vnum)
                    throw new FormatException($"USGS volcano list: no volcano number for '{name}' (entry {index})");
                if (Time(Str(e, "sent_utc")) is not { } sent)
                    throw new FormatException($"USGS volcano list: unreadable notice time for '{name}' (entry {index})");
                var level = Str(e, "alert_level") ?? "";
                var color = Str(e, "color_code") ?? "";
                if (level.Length == 0 || color.Length == 0)
                    log.Warn($"USGS volcanoes: '{name}' has no alert level or color code");
                var url = Uri.TryCreate(Str(e, "notice_url"), UriKind.Absolute, out var u) ? u : null;
                result.Add(new UsgsAlert(vnum, name, level, color, sent, url));
                index++;
            }
            return result;
        }
    }

    /// <summary>The volcano number, sent as a string ("311120") or a JSON number; null unless a positive whole number.</summary>
    private static int? Vnum(JsonElement e)
    {
        if (!e.TryGetProperty("vnum", out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number)
            return v.TryGetInt32(out var n) && n > 0 ? n : null;
        return v.ValueKind == JsonValueKind.String
               && int.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m > 0 ? m : null;
    }

    private static DateTime? Time(string? text) =>
        text is not null && DateTime.TryParseExact(text.Trim(), TimeFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
