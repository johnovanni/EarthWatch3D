using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using AstroCore.Earth;
using GlobeCore.Logging;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>Reads the Smithsonian/USGS weekly report RSS (ISO-8859-1). Bad items are logged and skipped.</summary>
public static partial class WeeklyReportReader
{
    private sealed record Parsed(WeeklyItem Item, DateOnly From, DateOnly To, DateTime? Published);

    /// <summary>The report, or null when no item could be read.</summary>
    public static WeeklyReport? Read(Stream s, IAppLog log)
    {
        var parsed = new List<Parsed>();
        DateTime? channelPublished = null;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using (var xr = XmlReader.Create(s, settings))
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.Load(xr);
            var channel = doc.SelectSingleNode("/rss/channel");
            if (channel is null) return null;
            channelPublished = ParseTime(channel.SelectSingleNode("pubDate")?.InnerText);
            foreach (XmlNode node in channel.SelectNodes("item")!)
            {
                var p = ReadItem(node, log);
                if (p is not null) parsed.Add(p);
            }
        }
        if (parsed.Count == 0) return null;

        var (from, to) = parsed.GroupBy(p => (p.From, p.To)).OrderByDescending(g => g.Count()).First().Key;
        var kept = new List<Parsed>();
        foreach (var p in parsed)
        {
            if (p.From == from && p.To == to) kept.Add(p);
            else log.Warn($"Weekly report: {p.Item.Name} is from another week ({p.From:yyyy-MM-dd} to {p.To:yyyy-MM-dd}); left out");
        }
        var items = kept.Select(p => p.Item).ToList();
        // The week's own items say when it was published; an item left out (another week) does not.
        var published = kept.Select(p => p.Published).Where(t => t is not null).Max() ?? channelPublished
            ?? new DateTime(to.Year, to.Month, to.Day, 0, 0, 0, DateTimeKind.Utc);
        return new WeeklyReport(from, to, published, items);
    }

    private static Parsed? ReadItem(XmlNode node, IAppLog log)
    {
        var title = node.SelectSingleNode("title")?.InnerText.Trim() ?? "";
        var m = TitlePattern().Match(title);
        if (!m.Success) { log.Warn($"Weekly report: unreadable title '{title}'; skipped"); return null; }
        var range = ParseRange(m.Groups["range"].Value);
        if (range is null) { log.Warn($"Weekly report: unreadable dates in '{title}'; skipped"); return null; }
        var guid = node.SelectSingleNode("guid")?.InnerText ?? "";
        var g = GuidPattern().Match(guid);
        if (!g.Success || !int.TryParse(g.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var vnum))
        { log.Warn($"Weekly report: no volcano number in '{title}'; skipped"); return null; }

        var kind = m.Groups["kind"].Value == "New" ? EruptionKind.New : EruptionKind.Continuing;
        var item = new WeeklyItem(vnum, m.Groups["name"].Value, m.Groups["country"].Value, kind, title,
            PlainText(node.SelectSingleNode("description")?.InnerText ?? ""), ReadPoint(node));
        return new Parsed(item, range.Value.From, range.Value.To, ParseTime(node.SelectSingleNode("pubDate")?.InnerText));
    }

    /// <summary>The georss:point is "lat lon"; null when absent or out of range.</summary>
    private static GeoPosition? ReadPoint(XmlNode node)
    {
        var text = node.SelectSingleNode("*[local-name()='point']")?.InnerText;
        var parts = text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts is { Length: 2 }
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)
            return new GeoPosition(lat, lon);
        return null;
    }

    /// <summary>"26 November-2 December 2026", "3-9 December 2026", "29 December 2026-4 January 2027" or
    /// "29 December-4 January 2027" (only the end's year: a start month after the end month is in the year before); a range longer than 14 days is rejected.</summary>
    public static (DateOnly From, DateOnly To)? ParseRange(string text)
    {
        var m = RangePattern().Match(text.Trim());
        if (!m.Success) return null;
        var d1 = int.Parse(m.Groups["d1"].Value, CultureInfo.InvariantCulture);
        var d2 = int.Parse(m.Groups["d2"].Value, CultureInfo.InvariantCulture);
        var y2 = int.Parse(m.Groups["y2"].Value, CultureInfo.InvariantCulture);
        var mon2 = Month(m.Groups["m2"].Value);
        var mon1 = m.Groups["m1"].Success ? Month(m.Groups["m1"].Value) : mon2;
        var y1 = m.Groups["y1"].Success ? int.Parse(m.Groups["y1"].Value, CultureInfo.InvariantCulture) : y2;
        if (mon1 is null || mon2 is null) return null;
        try
        {
            var to = new DateOnly(y2, mon2.Value, d2);
            var from = new DateOnly(y1, mon1.Value, d1);
            // Only the end's year given: a start month later than the end month (December-January) is in the year before.
            if (!m.Groups["y1"].Success && m.Groups["m1"].Success && mon1.Value > mon2.Value)
                from = new DateOnly(y2 - 1, mon1.Value, d1);
            return from <= to && to.DayNumber - from.DayNumber <= 14 ? (from, to) : null;
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static int? Month(string name)
    {
        var i = Array.FindIndex(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames, n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i is >= 0 and < 12 ? i + 1 : null;
    }

    private static DateTime? ParseTime(string? s) =>
        s is not null && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            ? t.UtcDateTime : null;

    /// <summary>The description is escaped HTML: decode entities, paragraphs become blank lines, a &lt;br&gt; a line break,
    /// other tags are dropped.</summary>
    private static string PlainText(string html)
    {
        var decoded = LineBreak().Replace(ParagraphEnd().Replace(html, "\n\n"), "\n");
        decoded = WebUtility.HtmlDecode(AnyTag().Replace(decoded, "")).Replace("\r\n", "\n");
        var paragraphs = decoded.Split("\n\n").Select(p => p.Trim()).Where(p => p.Length > 0);
        return string.Join("\n\n", paragraphs);
    }

    [GeneratedRegex(@"^(?<name>.+) \((?<country>[^)]+)\) - Report for (?<range>.+?) - (?<kind>New|Continuing) Eruptive Activity$")]
    private static partial Regex TitlePattern();

    [GeneratedRegex(@"#vn_(\d+)")]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"^(?<d1>\d{1,2})(?: (?<m1>[A-Za-z]+))?(?: (?<y1>\d{4}))?\s*-\s*(?<d2>\d{1,2}) (?<m2>[A-Za-z]+) (?<y2>\d{4})$")]
    private static partial Regex RangePattern();

    [GeneratedRegex(@"</p\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ParagraphEnd();

    [GeneratedRegex(@"[ \t]*<br\s*/?\s*>[ \t]*", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex AnyTag();
}
