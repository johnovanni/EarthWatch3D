using EarthWatch3D.Core.Events;

namespace EarthWatch3D.Core.Volcanoes;

/// <summary>How far the USGS alert levels can be trusted at a display time.</summary>
/// <remarks>
/// NotYetChecked: never checked. NoneSavedBefore: replay earlier than the first saved check. Current: the check
/// succeeded recently ("none above normal" is Current with no alerts). Stale: the latest check failed but the last
/// success is under 24 h old. Unknown: the last success is over 24 h old (or never), so no alert is shown.
/// NotCheckedThen: replay at a time more than an hour after the last successful check of the snapshot in force (the app
/// was not running, or could not reach USGS), so no alert is shown.
/// </remarks>
public enum AlertsState { NotYetChecked, NoneSavedBefore, Current, Stale, Unknown, NotCheckedThen }

/// <summary>What the Volcanoes layer shows at one display time.</summary>
/// <param name="Markers">One per volcano, report volcanoes first.</param>
/// <param name="Week">The weekly report in force; null before the first one.</param>
/// <param name="NoReportBefore">No report was published by the display time.</param>
/// <param name="ReportCheckFailing">Live only: the latest report check failed.</param>
/// <param name="ReportCheckedUtc">Live only: the last successful report check.</param>
/// <param name="Alerts">The USGS alerts in force (none when Unknown or NotCheckedThen).</param>
/// <param name="AlertsCheckedUtc">Live only: the last successful USGS check.</param>
/// <param name="AlertsCheckFailing">Live only: a USGS check has failed since the last success (or since the start, before any).</param>
public sealed record VolcanoView(IReadOnlyList<VolcanoMarker> Markers, WeeklyReport? Week, bool NoReportBefore,
    bool ReportCheckFailing, DateTime? ReportCheckedUtc, IReadOnlyList<UsgsAlert> Alerts, AlertsState AlertsState,
    DateTime? AlertsCheckedUtc, bool AlertsCheckFailing);
