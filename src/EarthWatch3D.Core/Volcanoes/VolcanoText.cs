using System.Globalization;
using EarthWatch3D.Core.Events;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>
/// The words the Volcanoes layer shows: the hover line, the details panel's lines and the report's dates. App wording is
/// US English; what the Smithsonian or USGS sent (names, alert levels, colors) is shown as sent. Dates do not follow the
/// PC's culture.
/// </summary>
public static class VolcanoText
{
    public const string ReportSource = "Smithsonian / USGS Weekly Volcanic Activity Report";
    public const string UsgsSource = "USGS Volcano Hazards Program";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>"26 Nov–2 Dec 2026", "3–9 Dec 2026", "29 Dec 2026–4 Jan 2027" (a single day: "3 Dec 2026").</summary>
    public static string ReportDates(DateOnly from, DateOnly to)
    {
        string last = to.ToString("d MMM yyyy", Invariant);
        if (from == to) return last;
        if (from.Year != to.Year) return from.ToString("d MMM yyyy", Invariant) + "–" + last;
        if (from.Month != to.Month) return from.ToString("d MMM", Invariant) + "–" + last;
        return from.Day.ToString(Invariant) + "–" + last;
    }

    /// <summary>"New eruptive activity" or "Continuing eruptive activity".</summary>
    public static string Activity(EruptionKind kind) =>
        kind == EruptionKind.New ? "New eruptive activity" : "Continuing eruptive activity";

    /// <summary>The level and color as USGS sent them: "WATCH / ORANGE".</summary>
    public static string AlertLevel(UsgsAlert a)
    {
        var parts = new[] { a.AlertLevel, a.ColorCode }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return parts.Count == 0 ? "level not given" : string.Join(" / ", parts);
    }

    /// <summary>
    /// The one-line tooltip: "Aira, Japan · Continuing eruptive activity · report for 26 Nov–2 Dec 2026", with
    /// " · USGS: WATCH / ORANGE (notice sent 11 Dec 2026)" for a US volcano with a raised alert. USGS gives when the
    /// notice was sent, not when the level changed: never "since".
    /// </summary>
    public static string HoverText(VolcanoMarker m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var parts = new List<string> { string.IsNullOrWhiteSpace(m.Country) ? m.Title : $"{m.Title}, {m.Country}" };
        if (m.Report is { } item)
        {
            parts.Add(Activity(item.Kind));
            if (m.Week is { } week) parts.Add("report for " + ReportDates(week.From, week.To));
        }
        if (m.Alert is { } a)
            parts.Add($"USGS: {AlertLevel(a)} (notice sent {a.NoticeSentUtc.ToString("d MMM yyyy", Invariant)})");
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Added to the hover of a volcano with an alert while the USGS checks fail: "US alerts as of 14:05 UTC; could not
    /// check since" (with the day when it was not <paramref name="nowUtc"/>'s).
    /// </summary>
    public static string AlertsAsOf(DateTime checkedUtc, DateTime nowUtc)
    {
        var format = checkedUtc.Date == nowUtc.Date ? "HH:mm" : "d MMM HH:mm";
        return $"US alerts as of {checkedUtc.ToString(format, Invariant)} UTC; could not check since";
    }

    /// <summary>Added to the hover of a US volcano before the first USGS check.</summary>
    public const string AlertsNotCheckedYet = "US alerts not checked yet";

    /// <summary>The card's line in a replay at a time the USGS alerts were not checked.</summary>
    public const string AlertsNotCheckedThen = "US alerts not checked at this time (the app was not running or could not reach USGS).";

    /// <summary>
    /// Added to the hover of a US volcano when the alerts are unknown (no successful check for over 24 hours): "US alert
    /// unknown: could not check since 16 Dec 12:00 UTC".
    /// </summary>
    public static string AlertUnknown(DateTime? checkedUtc) =>
        checkedUtc is { } at
            ? $"US alert unknown: could not check since {at.ToString("d MMM HH:mm", Invariant)} UTC"
            : "US alert unknown: could not check";

    /// <summary>The details panel's lines: country, the report's title as sent, its activity, dates and source, and the USGS alert.</summary>
    public static IReadOnlyList<(string Label, string Value)> DetailLines(VolcanoMarker m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var lines = new List<(string, string)>();
        if (!string.IsNullOrWhiteSpace(m.Country)) lines.Add(("Country", m.Country));
        if (m.Report is { } item)
        {
            if (!string.IsNullOrWhiteSpace(item.Title)) lines.Add(("Report title", item.Title));
            lines.Add(("Activity", Activity(item.Kind)));
            if (m.Week is { } week) lines.Add(("Report", ReportDates(week.From, week.To)));
            lines.Add(("Source", ReportSource));
        }
        if (m.Alert is { } a)
            lines.Add(("USGS", $"{AlertLevel(a)}, notice sent {a.NoticeSentUtc.ToString("d MMM yyyy HH:mm", Invariant)} UTC"));
        if (m.Report is null) lines.Add(("Source", UsgsSource));
        return lines;
    }

    /// <summary>The key's line naming the report shown: its dates, or that there is none (live) or none saved from before the display time (replay).</summary>
    public static string ReportLegend(WeeklyReport? week, bool live) =>
        week is not null ? $"Weekly report for {ReportDates(week.From, week.To)} (Smithsonian / USGS)."
        : live ? "No weekly report yet."
        : "No volcano report saved from before this time.";
}
